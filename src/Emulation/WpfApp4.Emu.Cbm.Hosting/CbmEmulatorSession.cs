using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Emu.Cbm.Hosting;

/// <summary>
/// Contents of a <c>.v20state</c> or <c>.p4state</c> file. Media in the drive and the recorder are not part of it.
/// <paramref name="Hardware"/> is the machine's own description of what is fitted (VIC-20: RAM blocks).
/// </summary>
public sealed record CbmSaveState(
    int Version, string ProfileId, [property: JsonPropertyName("RamBlocks")] int Hardware, long TotalCycles,
    Dictionary<string, byte[]> Sections);

public sealed record CbmTapeStatus(string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool IsWritable);

/// <summary>
/// Thread-safe host of an 8-bit Commodore: building the machine from local ROMs, frame stepping, pasted input, picture and
/// sound, 1541 (KERNAL level), Datasette, cartridge slot, joysticks, debugger access and save states. Changing the model or
/// the fitted hardware builds a new machine (a power cycle); the inserted disk, tape and cartridge stay in.
/// </summary>
/// <remarks>A derived constructor ends with <see cref="Start"/>.</remarks>
public abstract partial class CbmEmulatorSession : IRasterMachineSession, IDisposable, IMediaHolder, IEmulatorPrinterNotifications
{
    public const int AudioSampleRate = 44_100;
    public const int MaxPendingInput = 64 * 1024;
    private const int SaveStateVersion = 1;
    private const int RunSliceCycles = 1024;
    private const long MaxStateFileBytes = 4 * 1024 * 1024;
    private const long MaxMediaFileBytes = 64L * 1024 * 1024;
    private const byte RunStopKey = 0x03;

    // PETSCII codes of keys that have no character. On the Plus/4 the same codes are F1, F2, F3 and HELP, plain and shifted.
    private static readonly Dictionary<string, byte> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["F1"] = 0x85, ["F2"] = 0x89, ["F3"] = 0x86, ["F4"] = 0x8A, ["F5"] = 0x87, ["F6"] = 0x8B, ["F7"] = 0x88, ["F8"] = 0x8C,
        ["HELP"] = 0x8C, ["HOME"] = 0x13, ["CLR"] = 0x93, ["DEL"] = 0x14, ["INST"] = 0x94,
        ["UP"] = 0x91, ["DOWN"] = 0x11, ["LEFT"] = 0x9D, ["RIGHT"] = 0x1D,
    };

    private readonly Func<string, string?> _findRom;
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Queue<(CbmModifier Modifier, byte Key)> _pendingInput = new();
    private readonly WavStreamRecorder _wav = new();
    private readonly JoystickButtons[] _remoteJoystick = new JoystickButtons[2];
    private BuiltMachine? _built;
    private (string Description, Action<BuiltMachine> Mount)? _cartridge;
    private (string Path, bool Writable)? _disk;
    private (string Path, bool Writable)? _tape;
    private long _version;

    protected CbmEmulatorSession(Func<string, string?> findRom, PrinterTransport printerTransport = PrinterTransport.Iec)
    {
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        SelectedProfileId = string.Empty;
        PrinterTransport = printerTransport;
        _printerHost = new PrinterHost(printerTransport, AttachPrinterFromHost, render: RenderPrinterHost);
        _printerHost.Changed += OnPrinterHostChanged;
    }

    protected Lock Sync { get; } = new();

    public PrinterTransport PrinterTransport { get; }

    /// <summary>The running machine, or null when ROM files are missing. Use only inside <see cref="Sync"/>.</summary>
    protected BuiltMachine? Built => _built;

    /// <summary>The joystick the user holds, read once per frame; null when there is no host controller.</summary>
    public Func<JoystickButtons>? HostJoystick { get; set; }

    /// <summary>Optional per-port host joystick reader (1-based port); when set, takes precedence over <see cref="HostJoystick"/>.</summary>
    public Func<int, JoystickButtons>? HostJoystickForPort { get; set; }

    /// <summary>The control port the host controller is plugged into.</summary>
    public int HostJoystickPort { get; set; } = 1;

    /// <summary>The computer's end of the virtual RS-232 cable.</summary>
    public SerialSocket SerialSocket { get; } = new();

    /// <summary>Whether the selected model has a serial port; the machine then exposes it as the "rs232" device.</summary>
    public virtual bool HasSerialPort => false;

    public abstract int JoystickPortCount { get; }

    public virtual string CpuArchitecture => "MOS 6502";

    /// <summary>One line register summary for the debugger; null keeps the 6502 layout.</summary>
    public virtual string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => null;

    public abstract int FrameWidth { get; }

    public abstract int FrameHeight { get; }

    public abstract int FramesPerSecond { get; }

    public abstract int ClockHz { get; }

    public abstract IReadOnlyList<EmulatorProfileInfo> Profiles { get; }

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string SelectedProfileId { get; private set; }

    /// <summary>What is fitted besides the model; see <see cref="CbmSaveState"/>.</summary>
    protected int Hardware { get; private set; }

    /// <summary>False when ROM files are missing and there is no machine to run.</summary>
    public bool HasMachine
    {
        get
        {
            lock (Sync)
            {
                return _built is not null;
            }
        }
    }

    public bool IsRecordingWav => _wav.IsRecording;

    public bool DiskWritable { get; private set; }

    public string? DiskPath => _disk?.Path;

    public string? TapePath => _tape?.Path;

    public string? CartridgeDescription => _cartridge?.Description;

    public int PendingInputCount
    {
        get
        {
            lock (Sync)
            {
                return _pendingInput.Count;
            }
        }
    }

    public string? DiskName
    {
        get
        {
            lock (Sync)
            {
                return Drive?.ImageName;
            }
        }
    }

    private IMachineFrameDisplay? Display => (IMachineFrameDisplay?)_built?.Machine.Bus;

    private IFloppyDrive? Drive => ((FloppyDriveSet?)_built?.Devices["floppy"])?.Drives[0];

    private ICassetteDeck? Tape => (ICassetteDeck?)_built?.Devices["cassette"];

    public abstract IReadOnlyList<string> MissingRoms(string profileId);

    /// <summary>A machine for the profile and hardware, or null when the ROMs are missing or unusable.</summary>
    protected abstract BuiltMachine? Build(string profileId, int hardware);

    protected virtual bool IsValidHardware(int hardware) => hardware == 0;

    /// <summary>Reads memory for the debugger, without side effects.</summary>
    protected abstract byte Peek(BuiltMachine built, ushort address);

    /// <summary>Pulls the cartridge out of the machine, which resets it. Machines without a slot keep this empty.</summary>
    protected virtual void UnmountCartridge(BuiltMachine built)
    {
    }

    /// <summary>Disk image extensions the drive accepts.</summary>
    protected virtual IReadOnlyList<string> DiskExtensions => [".d64", ".prg"];

    /// <summary>Called before each emulated frame, inside <see cref="Sync"/>.</summary>
    protected virtual void OnFrameStarting(BuiltMachine built)
    {
    }

    /// <summary>Called after another machine took over, inside <see cref="Sync"/>.</summary>
    protected virtual void OnMachineBuilt()
    {
    }

    /// <summary>Selects the first model and builds it when its ROMs are present.</summary>
    protected void Start(string profileId)
    {
        lock (Sync)
        {
            SelectedProfileId = profileId;
            _built = Build(profileId, Hardware);
            AttachPrinterUnsafe();
            OnMachineBuilt();
        }
    }

    public bool SelectProfile(string profileId) => IsKnownProfile(profileId) && Replace(profileId, Hardware);

    /// <summary>Builds the selected profile and fitted hardware together, leaving the current machine intact on failure.</summary>
    public bool Configure(string profileId, int hardware)
    {
        lock (Sync)
        {
            return IsKnownProfile(profileId) && IsValidHardware(hardware)
                && ((_built is not null && SelectedProfileId == profileId && Hardware == hardware) || Replace(profileId, hardware));
        }
    }

    /// <summary>Fits other hardware and power cycles. False when it is invalid or the ROMs are missing.</summary>
    protected bool Fit(int hardware)
    {
        lock (Sync)
        {
            return hardware == Hardware || (IsValidHardware(hardware) && Replace(SelectedProfileId, hardware));
        }
    }

    public void PowerCycle()
    {
        lock (Sync)
        {
            if (!Replace(SelectedProfileId, Hardware))
            {
                Reset();
            }
        }
    }

    public void Reset()
    {
        lock (Sync)
        {
            _pendingInput.Clear();
            StopTapeUnsafe();
            _built?.Machine.Reset();
            BreakpointHit = false;
            _version++;
        }
    }

    /// <summary>The state set remotely (MCP) is held until replaced. False for a port the machine does not have.</summary>
    public bool SetJoystick(int port, JoystickButtons buttons)
    {
        if (port < 1 || port > JoystickPortCount)
        {
            return false;
        }

        lock (Sync)
        {
            _remoteJoystick[port - 1] = buttons;
            ((IJoystickInput?)_built?.Machine.Bus)?.SetJoystick(port, buttons);
        }

        return true;
    }

    public bool StepFrame()
    {
        int portCount = JoystickPortCount;
        Span<JoystickButtons> hostPorts = portCount <= 8
            ? stackalloc JoystickButtons[portCount]
            : new JoystickButtons[portCount];

        Func<int, JoystickButtons>? perPort = HostJoystickForPort;
        if (perPort is not null)
        {
            for (int i = 0; i < portCount; i++)
            {
                hostPorts[i] = perPort(i + 1);
            }
        }
        else
        {
            JoystickButtons host = HostJoystick?.Invoke() ?? JoystickButtons.None;
            if (HostJoystickPort >= 1 && HostJoystickPort <= portCount)
            {
                hostPorts[HostJoystickPort - 1] = host;
            }
        }

        lock (Sync)
        {
            BreakpointHit = false;
            if (_built is null)
            {
                return false;
            }

            for (int port = 1; port <= portCount; port++)
            {
                ((IJoystickInput)_built.Machine.Bus).SetJoystick(
                    port, _remoteJoystick[port - 1] | hostPorts[port - 1]);
            }

            OnFrameStarting(_built);
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                FeedInputUnsafe();
                ServeSerialUnsafe();
                long cycles = _breakpoints.Count > 0
                    ? _built.Machine.RunInstruction()
                    : _built.Machine.Run(Math.Min(RunSliceCycles, budget - executed), CancellationToken.None).CyclesExecuted;
                if (cycles <= 0)
                {
                    break;
                }

                executed += cycles;
                BreakpointHit = _breakpoints.Contains((ushort)_built.Machine.Cpu.ProgramCounter);
            }

            TotalCycles += executed;
            _version++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (Sync)
        {
            if (_built is null)
            {
                return;
            }

            BreakpointHit = false;
            FeedInputUnsafe();
            ServeSerialUnsafe();
            TotalCycles += _built.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>
    /// Types or pastes text. Escape is RUN/STOP, a form feed is CLR, arrow characters are the cursor keys. Keys without a
    /// character are written in braces: <c>{F1}</c>..<c>{F8}</c>, <c>{HELP}</c>, <c>{HOME}</c>, <c>{CLR}</c>, <c>{DEL}</c>,
    /// <c>{INST}</c>, <c>{UP}</c>, <c>{DOWN}</c>, <c>{LEFT}</c>, <c>{RIGHT}</c>, and one character with CTRL or C=: <c>{CTRL+3}</c>, <c>{CBM+A}</c>.
    /// A text that does not fit in the paste buffer is refused as a whole.
    /// </summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string input = text.Replace("\r\n", "\r", StringComparison.Ordinal);
        List<(CbmModifier Modifier, byte Key)> keys = [];
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == '{' && input.IndexOf('}', i) is int end and > 0 && TryParseKey(input[(i + 1)..end], out var named))
            {
                keys.Add(named);
                i = end;
                continue;
            }

            char c = Translate(input[i]);
            // The keyboard takes terminal escape sequences for the keys that have no ASCII code.
            string? sequence = c switch
            {
                '\u2191' => "\u001B[A",
                '\u2193' => "\u001B[B",
                '\u2192' => "\u001B[C",
                '\u2190' => "\u001B[D",
                '\f' => "\u001B[19~",
                _ => null,
            };
            if (sequence is not null)
            {
                keys.AddRange(sequence.Select(s => (CbmModifier.None, (byte)s)));
            }
            else if (c == '\u001B')
            {
                keys.Add((CbmModifier.None, RunStopKey));
            }
            else if (c is >= ' ' and <= '~' or '\r' or '\n' or '\b')
            {
                keys.Add((CbmModifier.None, (byte)c));
            }
        }

        lock (Sync)
        {
            // A key held with CTRL or C= on a keyboard without them would never leave the queue.
            if (_built is null || keys.Count == 0 || _pendingInput.Count + keys.Count > MaxPendingInput
                || (_built.Devices["keyboard"] is not ICbmModifierKeys && keys.Any(k => k.Modifier != CbmModifier.None)))
            {
                return false;
            }

            keys.ForEach(_pendingInput.Enqueue);
            return true;
        }
    }

    /// <summary>Turns a typed or pasted character into the one the machine's current character set needs (PET: APL).</summary>
    protected virtual char Translate(char c) => c;

    /// <summary>Holds or releases CTRL or C=.</summary>
    public void SetModifier(CbmModifier modifier, bool held)
    {
        lock (Sync)
        {
            (_built?.Devices["keyboard"] as ICbmModifierKeys)?.SetModifier(modifier, held);
        }
    }

    private static bool TryParseKey(string name, out (CbmModifier Modifier, byte Key) key)
    {
        if (NamedKeys.TryGetValue(name, out byte code))
        {
            key = (CbmModifier.None, code);
            return true;
        }

        int plus = name.IndexOf('+', StringComparison.Ordinal);
        CbmModifier modifier = plus < 0 ? CbmModifier.None : name[..plus].ToUpperInvariant() switch
        {
            "CTRL" => CbmModifier.Control,
            "CBM" => CbmModifier.Commodore,
            _ => CbmModifier.None,
        };
        if (modifier != CbmModifier.None && name.Length == plus + 2 && name[^1] is > ' ' and <= '~')
        {
            key = (modifier, (byte)name[^1]);
            return true;
        }

        key = default;
        return false;
    }

    public string ReadScreenText()
    {
        lock (Sync)
        {
            if (Display is not { } display)
            {
                return string.Empty;
            }

            ReadOnlySpan<byte> cells = display.TextCells;
            int columns = display.Columns;
            StringBuilder text = new();
            for (int index = 0; index < cells.Length; index++)
            {
                _ = text.Append(ScreenCharacter(cells[index]));
                if ((index + 1) % columns == 0)
                {
                    _ = text.Append('\n');
                }
            }

            return text.ToString();
        }
    }

    /// <summary>The text of one screen cell: by default a screen code of the upper case set, where bit 7 is reverse video.</summary>
    protected virtual char ScreenCharacter(byte cell)
    {
        int code = cell & 0x7F;
        return code switch { 0 => '@', >= 1 and <= 26 => (char)('A' + code - 1), >= 32 and <= 63 => (char)code, _ => '.' };
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        }

        lock (Sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            if (Display is { } display)
            {
                _ = display.CopyFrameTo(bgra);
            }
            else
            {
                bgra.Fill(0xFF000000);
            }

            return true;
        }
    }

    public int ReadAudioSamples(Span<short> destination)
    {
        IAudioStreamSource? source;
        lock (Sync)
        {
            source = (IAudioStreamSource?)_built?.Machine.Bus;
        }

        if (source is null)
        {
            destination.Clear();
            return 0;
        }

        int read = source.ReadSamples(destination);
        if (read > 0 && _wav.IsRecording)
        {
            _wav.WriteSamples(destination[..read]);
        }

        return read;
    }

    public void StartWavRecording(string filePath) => _wav.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wav.Stop();

    /// <summary>
    /// Inserts a disk image (a <c>.prg</c> becomes a one-file disk). Without <paramref name="writable"/> the file is never changed.
    /// </summary>
    public void InsertDisk(string path, bool writable)
    {
        CheckMedia(path, [.. DiskExtensions]);
        lock (MediaLocks.Sync)
        lock (Sync)
        {
            IFloppyDrive drive = Drive ?? throw new InvalidOperationException("There is no machine.");
            // A .prg goes onto a made-up disk and a .d80 is read only: neither file is ever written.
            bool neverWritten = Path.GetExtension(path).ToUpperInvariant() is ".PRG" or ".D80";
            MediaLocks.Claim(this, "disk", path, writable && !neverWritten);
            drive.Insert(path, writable);
            _disk = (path, writable);
            DiskWritable = drive.IsWritable;
        }
    }

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (Sync)
            {
                List<MediaUse> media = [];
                // Asked of the drives: a disk or tape whose file changed outside carries on in a new one.
                if (_disk is not null && Drive?.ImagePath is { } disk)
                {
                    media.Add(new MediaUse("disk", disk, DiskWritable));
                }

                if (_tape is { } tape)
                {
                    media.Add(new MediaUse("tape", Tape?.ImagePath ?? tape.Path, tape.Writable));
                }

                return media;
            }
        }
    }

    public void EjectDisk()
    {
        lock (Sync)
        {
            Drive?.Eject();
            _disk = null;
            DiskWritable = false;
        }
    }

    /// <summary>Puts a TAP tape into the Datasette. With <paramref name="writable"/> a missing file is created.</summary>
    public void InsertTape(string path, bool writable)
    {
        CheckMedia(path, ".tap");
        lock (MediaLocks.Sync)
        lock (Sync)
        {
            ICassetteDeck deck = Tape ?? throw new InvalidOperationException("There is no machine.");
            MediaLocks.Claim(this, "tape", path, writable);
            StopTapeUnsafe();
            deck.Insert(path, writable);
            _tape = (path, writable);
        }
    }

    /// <summary>play, record, stop, rewind or eject. False when there is no tape or the action is unknown.</summary>
    /// <exception cref="InvalidOperationException">Recording on a write protected tape.</exception>
    public bool ControlTape(string action)
    {
        lock (Sync)
        {
            if (Tape is not { HasTape: true } deck)
            {
                return false;
            }

            switch (action?.ToUpperInvariant())
            {
                case "PLAY":
                    deck.Play();
                    return true;
                case "RECORD":
                    deck.Record();
                    return deck.Mode == CassetteMode.Recording;
                case "STOP":
                    deck.Stop();
                    return true;
                case "REWIND":
                    deck.Rewind();
                    return true;
                case "EJECT":
                    deck.Eject();
                    _tape = null;
                    return true;
                default:
                    return false;
            }
        }
    }

    public CbmTapeStatus ReadTapeStatus()
    {
        lock (Sync)
        {
            return Tape is { } deck
                ? new CbmTapeStatus(deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable)
                : new CbmTapeStatus(null, CassetteMode.Stopped, default, default, false);
        }
    }

    /// <summary>Plugs a loaded cartridge in; <paramref name="mount"/> runs again whenever another machine is built.</summary>
    protected void MountCartridge(string description, Action<BuiltMachine> mount)
    {
        ArgumentNullException.ThrowIfNull(mount);
        lock (Sync)
        {
            BuiltMachine built = _built ?? throw new InvalidOperationException("There is no machine.");
            _cartridge = (description, mount);
            _pendingInput.Clear();
            mount(built);
            _version++;
        }
    }

    public bool EjectCartridge()
    {
        lock (Sync)
        {
            if (_cartridge is null)
            {
                return false;
            }

            _cartridge = null;
            _pendingInput.Clear();
            if (_built is not null)
            {
                UnmountCartridge(_built);
            }

            _version++;
            return true;
        }
    }

    public virtual IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (Sync)
        {
            if (_built?.Machine.Cpu is not IDebuggableCpu cpu)
            {
                return [];
            }

            return
            [
                new("PC", (uint)cpu.GetRegister("PC"), 16),
                new("A", (uint)cpu.GetRegister("A"), 8),
                new("X", (uint)cpu.GetRegister("X"), 8),
                new("Y", (uint)cpu.GetRegister("Y"), 8),
                new("SP", (uint)cpu.GetRegister("SP"), 8),
                new("P", (uint)cpu.GetRegister("P"), 8),
            ];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (Sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = PeekUnsafe(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    public virtual string DisassembleAt(uint address, int instructionCount)
    {
        lock (Sync)
        {
            return _built is null
                ? string.Empty
                : Disassembler6502.Disassemble(
                    (ushort)address, instructionCount, PeekUnsafe, (ushort)_built.Machine.Cpu.ProgramCounter, _breakpoints);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (Sync)
        {
            if (_breakpoints.Add((ushort)address))
            {
                return true;
            }

            _ = _breakpoints.Remove((ushort)address);
            return false;
        }
    }

    public void ClearBreakpoints()
    {
        lock (Sync)
        {
            _breakpoints.Clear();
            BreakpointHit = false;
        }
    }

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (Sync)
        {
            return [.. _breakpoints.Order().Select(static address => (uint)address)];
        }
    }

    /// <exception cref="NotSupportedException">There is no machine, or a cartridge is inserted.</exception>
    public byte[] SaveState()
    {
        lock (Sync)
        {
            if (_built?.Machine.Cpu is not IMachineSnapshot snapshot)
            {
                throw new NotSupportedException("There is no machine.");
            }

            return JsonSerializer.SerializeToUtf8Bytes(new CbmSaveState(
                SaveStateVersion, SelectedProfileId, Hardware, TotalCycles,
                new Dictionary<string, byte[]>(snapshot.CaptureSections())));
        }
    }

    /// <summary>Restores a state. The running machine is replaced only after the whole file was accepted.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes)
        {
            throw new InvalidDataException("The save state file is too large.");
        }

        try
        {
            CbmSaveState? state = JsonSerializer.Deserialize<CbmSaveState>(data);
            if (state is not { Version: SaveStateVersion, Sections: not null }
                || !IsKnownProfile(state.ProfileId)
                || !IsValidHardware(state.Hardware)
                || state.TotalCycles < 0)
            {
                throw new InvalidDataException("Not a usable save state of this machine.");
            }

            lock (Sync)
            {
                if (_cartridge is not null)
                {
                    throw new InvalidDataException("Remove the cartridge before loading a state.");
                }

                BuiltMachine built = Build(state.ProfileId, state.Hardware)
                    ?? throw new InvalidDataException("The ROMs for this state are missing.");
                ((IMachineSnapshot)built.Machine.Cpu).RestoreSections(state.Sections);
                SwapUnsafe(built, state.ProfileId, state.Hardware);
                TotalCycles = state.TotalCycles;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException or NullReferenceException)
        {
            throw new InvalidDataException("Not a usable save state of this machine.", ex);
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            MediaLocks.Unregister(this);
        }

        if (!disposing)
        {
            return;
        }

        lock (Sync)
        {
            _printerHost.Dispose();
            StopTapeUnsafe();
        }

        _wav.Dispose();
    }

    /// <summary>Looks for <c>roms/&lt;folder&gt;/&lt;file&gt;</c> in the application folder and its parents.</summary>
    protected static string? FindLocalRom(string folder, string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", folder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The ROM's bytes, or null when the file is missing, unreadable or of another size.</summary>
    protected byte[]? ReadRom(string fileName, int length)
    {
        try
        {
            return _findRom(fileName) is { } path && new FileInfo(path).Length == length ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    protected static void CheckMedia(string path, params string[] extensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(extensions);
        if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Expected {string.Join(", ", extensions)}.");
        }

        if (File.Exists(path) && new FileInfo(path).Length > MaxMediaFileBytes)
        {
            throw new InvalidDataException("The file is too large.");
        }
    }

    private bool IsKnownProfile(string? profileId) => Profiles.Any(p => p.Id == profileId);

    private bool Replace(string profileId, int hardware)
    {
        lock (Sync)
        {
            if (Build(profileId, hardware) is not { } built)
            {
                return false;
            }

            SwapUnsafe(built, profileId, hardware);
            return true;
        }
    }

    private void SwapUnsafe(BuiltMachine built, string profileId, int hardware)
    {
        // Ends a recording and writes a changed disk before the old machine goes away.
        StopTapeUnsafe();
        if (_disk is { } current)
        {
            string? file = Drive?.ImagePath;
            Drive?.Eject(); // writes the disk, which may move it to a new file
            _disk = (Drive?.ImagePath ?? file ?? current.Path, current.Writable);
        }

        if (_tape is { } inDeck && Tape?.ImagePath is { } tapeFile)
        {
            _tape = (tapeFile, inDeck.Writable);
        }

        _built = built;
        SelectedProfileId = profileId;
        Hardware = hardware;
        if (_disk is { } disk)
        {
            TryReinsert(() => Drive!.Insert(disk.Path, disk.Writable), () => _disk = null);
        }

        if (_tape is { } tape)
        {
            TryReinsert(() => Tape!.Insert(tape.Path, tape.Writable), () => _tape = null);
        }

        _cartridge?.Mount(built);
        _pendingInput.Clear();
        TotalCycles = 0;
        BreakpointHit = false;
        _version++;
        AttachPrinterUnsafe();
        OnMachineBuilt();
    }

    private static void TryReinsert(Action insert, Action forget)
    {
        try
        {
            insert();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            forget();
        }
    }

    private void StopTapeUnsafe()
    {
        try
        {
            Tape?.Stop();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file cannot be written right now. The recorder keeps the recording, so Stop can be retried.
        }
    }

    private byte PeekUnsafe(ushort address) => _built is null ? (byte)0xFF : Peek(_built, address);

    private void ServeSerialUnsafe()
    {
        // A port with line settings takes the cable's format and control lines; the socket unplugs the other route.
        if (HasSerialPort && _built?.Devices.GetValueOrDefault("serial-line") is ISerialMachinePort linePort)
        {
            SerialSocket.Serve(linePort);
            return;
        }

        IConsoleEndpoint? port = HasSerialPort ? _built?.Devices.GetValueOrDefault("rs232") as IConsoleEndpoint : null;
        SerialSocket.Serve(
            port,
            received =>
            {
                port!.OutputByte += received;
                return () => port.OutputByte -= received;
            },
            value => port!.TryEnqueueInput(value));
    }

    private void FeedInputUnsafe()
    {
        if (_built?.Devices["keyboard"] is not IConsoleEndpoint keyboard)
        {
            return;
        }

        while (_pendingInput.TryPeek(out (CbmModifier Modifier, byte Key) next)
            && (next.Modifier == CbmModifier.None
                ? keyboard.TryEnqueueInput(next.Key)
                : keyboard is ICbmModifierKeys modified && modified.TryEnqueueChord(next.Modifier, next.Key)))
        {
            _ = _pendingInput.Dequeue();
        }
    }
}
