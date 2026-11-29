using System.IO;
using System.Text;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Plus4.Services;

/// <summary>Contents of a <c>.p4state</c> file. Media in the drive and the recorder are not part of it.</summary>
public sealed record Plus4SaveState(int Version, string ProfileId, long TotalCycles, Dictionary<string, byte[]> Sections);

public sealed record Plus4TapeStatus(string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool IsWritable);

/// <summary>
/// Thread-safe host of the Plus/4, C16 and C116: ROMs from the ignored <c>roms/plus4</c> folder, PAL/NTSC, 1541 (KERNAL level),
/// Datasette, cartridge, two joysticks, TED sound, debugger access and save states. Changing the model builds a new machine
/// (a power cycle); the inserted disk, tape and cartridge stay in.
/// </summary>
public sealed class Plus4EmulatorSession : IRasterMachineSession, IDisposable
{
    public const string DefaultProfileId = "plus4-pal";
    public const string BasicRomFile = "plus4-basic.318006-01.bin";
    public const string PalKernalRomFile = "plus4-kernal.318005-05.bin";
    public const string NtscKernalRomFile = "plus4-kernal.318004-05.bin";
    public const string FunctionLowRomFile = "plus4-3plus1-lo.317053-01.bin";
    public const string FunctionHighRomFile = "plus4-3plus1-hi.317054-01.bin";
    public const int MaxPendingInput = 64 * 1024;
    private const int SaveStateVersion = 1;
    private const int RunSliceCycles = 1024;
    private const long MaxStateFileBytes = 4 * 1024 * 1024;
    private const long MaxMediaFileBytes = 64L * 1024 * 1024;
    private const byte RunStopKey = 0x03;

    private readonly Lock _sync = new();
    private readonly Func<string, string?> _findRom;
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Queue<byte> _pendingInput = new();
    private readonly WavStreamRecorder _wav = new();
    private BuiltMachine? _built;
    private Plus4Cartridge? _cartridge;
    private (string Path, bool Writable)? _disk;
    private (string Path, bool Writable)? _tape;
    private readonly JoystickButtons[] _remoteJoystick = new JoystickButtons[2];
    private long _version;

    public Plus4EmulatorSession()
        : this(FindLocalRom)
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public Plus4EmulatorSession(Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        SelectedProfileId = DefaultProfileId;
        _built = Build(SelectedProfileId);
        HasFunctionRoms = _built is not null && ReadRom(FunctionLowRomFile) is not null && ReadRom(FunctionHighRomFile) is not null;
    }

    /// <summary>The joystick the user holds, read once per frame; null when there is no host controller.</summary>
    public Func<JoystickButtons>? HostJoystick { get; set; }

    /// <summary>The control port the host controller is plugged into.</summary>
    public int HostJoystickPort { get; set; } = 1;

    public int FrameWidth => Ted7360.CanvasWidth;

    public int FrameHeight => Ted7360.CanvasHeight;

    public int FramesPerSecond => IsNtsc ? 60 : 50;

    public int ClockHz => IsNtsc ? Plus4Machine.NtscClockHz : Plus4Machine.PalClockHz;

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string SelectedProfileId { get; private set; }

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
    [
        new(DefaultProfileId, "Plus/4 · 64 KB · PAL"),
        new("plus4-ntsc", "Plus/4 · 64 KB · NTSC"),
        new("c16-pal", "C16 · 16 KB · PAL"),
        new("c16-ntsc", "C16 · 16 KB · NTSC"),
        new("c116-pal", "C116 · 16 KB · PAL"),
    ];

    /// <summary>True when the built-in 3-plus-1 programs are mapped (Plus/4 with both function ROMs).</summary>
    public bool HasFunctionRoms { get; private set; }

    /// <summary>False when ROM files are missing and there is no machine to run.</summary>
    public bool HasMachine
    {
        get
        {
            lock (_sync)
            {
                return _built is not null;
            }
        }
    }

    public const int AudioSampleRate = 44_100;

    public bool IsRecordingWav => _wav.IsRecording;

    public bool DiskWritable { get; private set; }

    public string? DiskPath => _disk?.Path;

    public string? TapePath => _tape?.Path;

    public string? CartridgeDescription => _cartridge is null ? null : $"{_cartridge.Name} • {_cartridge.SizeKb} KB";

    public int PendingInputCount
    {
        get
        {
            lock (_sync)
            {
                return _pendingInput.Count;
            }
        }
    }

    private bool IsNtsc => IsNtscProfile(SelectedProfileId);

    private Plus4Bus? Bus => (Plus4Bus?)_built?.Machine.Bus;

    private IFloppyDrive? Drive => ((FloppyDriveSet?)_built?.Devices["floppy"])?.Drives[0];

    public IReadOnlyList<string> MissingRoms(string profileId)
    {
        string[] needed = [BasicRomFile, IsNtscProfile(profileId) ? NtscKernalRomFile : PalKernalRomFile];
        return [.. needed.Where(file => ReadRom(file) is null)];
    }

    public bool SelectProfile(string profileId)
    {
        if (!IsKnownProfile(profileId))
        {
            return false;
        }

        lock (_sync)
        {
            return ReplaceUnsafe(profileId);
        }
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            if (!ReplaceUnsafe(SelectedProfileId))
            {
                Reset();
            }
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _pendingInput.Clear();
            StopTapeUnsafe();
            _built?.Machine.Reset();
            BreakpointHit = false;
            _version++;
        }
    }

    /// <summary>The state set remotely (MCP) is held until replaced. False for a port other than 1 or 2.</summary>
    public bool SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is not (1 or 2))
        {
            return false;
        }

        lock (_sync)
        {
            _remoteJoystick[port - 1] = buttons;
            Bus?.SetJoystick(port, buttons);
        }

        return true;
    }

    public bool StepFrame()
    {
        JoystickButtons host = HostJoystick?.Invoke() ?? JoystickButtons.None;
        lock (_sync)
        {
            BreakpointHit = false;
            if (_built is null)
            {
                return false;
            }

            for (int port = 1; port <= 2; port++)
            {
                Bus!.SetJoystick(port, _remoteJoystick[port - 1] | (port == HostJoystickPort ? host : JoystickButtons.None));
            }

            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                FeedInputUnsafe();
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
        lock (_sync)
        {
            if (_built is null)
            {
                return;
            }

            BreakpointHit = false;
            FeedInputUnsafe();
            TotalCycles += _built.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>
    /// Types or pastes text. Escape is RUN/STOP, a form feed is CLR, arrow characters are the cursor keys.
    /// A text that does not fit in the paste buffer is refused as a whole.
    /// </summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<byte> keys = [];
        foreach (char c in text.Replace("\r\n", "\r", StringComparison.Ordinal))
        {
            // The keyboard takes terminal escape sequences for the keys that have no ASCII code.
            string? sequence = c switch
            {
                '↑' => "\u001B[A",
                '↓' => "\u001B[B",
                '→' => "\u001B[C",
                '←' => "\u001B[D",
                '\f' => "\u001B[19~",
                _ => null,
            };
            if (sequence is not null)
            {
                keys.AddRange(Encoding.ASCII.GetBytes(sequence));
            }
            else if (c == '\u001B')
            {
                keys.Add(RunStopKey);
            }
            else if (c is >= ' ' and <= '~' or '\r' or '\n' or '\b')
            {
                keys.Add((byte)c);
            }
        }

        lock (_sync)
        {
            if (_built is null || keys.Count == 0 || _pendingInput.Count + keys.Count > MaxPendingInput)
            {
                return false;
            }

            keys.ForEach(_pendingInput.Enqueue);
            return true;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (Bus is not { } bus)
            {
                return string.Empty;
            }

            ReadOnlySpan<byte> cells = bus.TextCells;
            int columns = bus.Columns;
            StringBuilder text = new();
            for (int index = 0; index < cells.Length; index++)
            {
                // Screen codes of the upper case set; bit 7 is reverse video.
                int code = cells[index] & 0x7F;
                _ = text.Append(code switch { 0 => '@', >= 1 and <= 26 => (char)('A' + code - 1), >= 32 and <= 63 => (char)code, _ => '.' });
                if ((index + 1) % columns == 0)
                {
                    _ = text.Append('\n');
                }
            }

            return text.ToString();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        }

        lock (_sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            if (Bus is { } bus)
            {
                _ = bus.CopyFrameTo(bgra);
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
        Plus4Bus? bus;
        lock (_sync)
        {
            bus = Bus;
        }

        if (bus is null)
        {
            destination.Clear();
            return 0;
        }

        int read = bus.ReadSamples(destination);
        if (read > 0 && _wav.IsRecording)
        {
            _wav.WriteSamples(destination[..read]);
        }

        return read;
    }

    public void StartWavRecording(string filePath) => _wav.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wav.Stop();

    /// <summary>
    /// Inserts a <c>.d64</c> image, or a <c>.prg</c> as a one-file disk. Without <paramref name="writable"/> the file is never changed.
    /// </summary>
    public void InsertDisk(string path, bool writable)
    {
        CheckMedia(path, ".d64", ".prg");
        lock (_sync)
        {
            IFloppyDrive drive = Drive ?? throw new InvalidOperationException("There is no machine.");
            drive.Insert(path, writable);
            _disk = (path, writable);
            DiskWritable = drive.IsWritable;
        }
    }

    public void EjectDisk()
    {
        lock (_sync)
        {
            Drive?.Eject();
            _disk = null;
            DiskWritable = false;
        }
    }

    public string? DiskName
    {
        get
        {
            lock (_sync)
            {
                return Drive?.ImageName;
            }
        }
    }

    /// <summary>Puts a TAP tape into the Datasette. With <paramref name="writable"/> a missing file is created.</summary>
    public void InsertTape(string path, bool writable)
    {
        CheckMedia(path, ".tap");
        lock (_sync)
        {
            Plus4Bus bus = Bus ?? throw new InvalidOperationException("There is no machine.");
            StopTapeUnsafe();
            bus.Tape.Insert(path, writable);
            _tape = (path, writable);
        }
    }

    /// <summary>play, record, stop, rewind or eject. False when there is no tape or the action is unknown.</summary>
    /// <exception cref="InvalidOperationException">Recording on a write protected tape.</exception>
    public bool ControlTape(string action)
    {
        lock (_sync)
        {
            if (Bus?.Tape is not { HasTape: true } deck)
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

    public Plus4TapeStatus ReadTapeStatus()
    {
        lock (_sync)
        {
            return Bus?.Tape is { } deck
                ? new Plus4TapeStatus(deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable)
                : new Plus4TapeStatus(null, CassetteMode.Stopped, default, default, false);
        }
    }

    /// <summary>
    /// Inserts a <c>.crt</c> or a raw 8-64 KB image, or one to four window files (<c>.c1l .c1h .c2l .c2h</c>), and resets the machine.
    /// </summary>
    public void InsertCartridge(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (string path in paths)
        {
            CheckMedia(path, ".crt", ".bin", ".rom", ".c1l", ".c1h", ".c2l", ".c2h");
        }

        Plus4Cartridge cartridge = Plus4Cartridge.Load(paths);
        lock (_sync)
        {
            Plus4Bus bus = Bus ?? throw new InvalidOperationException("There is no machine.");
            _cartridge = cartridge;
            _pendingInput.Clear();
            bus.Insert(cartridge);
            _version++;
        }
    }

    public bool EjectCartridge()
    {
        lock (_sync)
        {
            if (_cartridge is null)
            {
                return false;
            }

            _cartridge = null;
            _pendingInput.Clear();
            Bus?.Eject();
            _version++;
            return true;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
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

    public byte[] ReadMemory(ushort address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = PeekUnsafe(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    public string DisassembleAt(ushort address, int instructionCount)
    {
        lock (_sync)
        {
            return _built is null
                ? string.Empty
                : Disassembler6502.Disassemble(
                    address, instructionCount, PeekUnsafe, (ushort)_built.Machine.Cpu.ProgramCounter, _breakpoints);
        }
    }

    public bool ToggleBreakpoint(ushort address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add(address))
            {
                return true;
            }

            _ = _breakpoints.Remove(address);
            return false;
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
            BreakpointHit = false;
        }
    }

    public IReadOnlyList<ushort> GetBreakpoints()
    {
        lock (_sync)
        {
            return [.. _breakpoints.Order()];
        }
    }

    /// <exception cref="NotSupportedException">There is no machine, or a cartridge is inserted.</exception>
    public byte[] SaveState()
    {
        lock (_sync)
        {
            if (_built?.Machine.Cpu is not IMachineSnapshot snapshot)
            {
                throw new NotSupportedException("There is no machine.");
            }

            return JsonSerializer.SerializeToUtf8Bytes(new Plus4SaveState(
                SaveStateVersion, SelectedProfileId, TotalCycles,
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
            Plus4SaveState? state = JsonSerializer.Deserialize<Plus4SaveState>(data);
            if (state is not { Version: SaveStateVersion, Sections: not null }
                || !IsKnownProfile(state.ProfileId)
                || state.TotalCycles < 0)
            {
                throw new InvalidDataException("Not a usable Plus/4 save state.");
            }

            lock (_sync)
            {
                if (_cartridge is not null)
                {
                    throw new InvalidDataException("Remove the cartridge before loading a state.");
                }

                BuiltMachine built = Build(state.ProfileId)
                    ?? throw new InvalidDataException("The ROMs for this state are missing.");
                ((IMachineSnapshot)built.Machine.Cpu).RestoreSections(state.Sections);
                SwapUnsafe(built, state.ProfileId);
                TotalCycles = state.TotalCycles;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException or NullReferenceException)
        {
            throw new InvalidDataException("Not a usable VIC-20 save state.", ex);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            StopTapeUnsafe();
        }

        _wav.Dispose();
    }

    private static bool IsNtscProfile(string profileId) => profileId.EndsWith("-ntsc", StringComparison.Ordinal);

    private bool IsKnownProfile(string? profileId) => Profiles.Any(p => p.Id == profileId);

    private static string? FindLocalRom(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "plus4", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static void CheckMedia(string path, params string[] extensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Expected {string.Join(", ", extensions)}.");
        }

        if (File.Exists(path) && new FileInfo(path).Length > MaxMediaFileBytes)
        {
            throw new InvalidDataException("The file is too large.");
        }
    }

    private byte[]? ReadRom(string fileName)
    {
        try
        {
            return _findRom(fileName) is { } path && new FileInfo(path).Length == Plus4RomSet.RomSize ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private BuiltMachine? Build(string profileId)
    {
        bool ntsc = IsNtscProfile(profileId);
        bool plus4 = profileId.StartsWith("plus4", StringComparison.Ordinal);
        byte[]? basic = ReadRom(BasicRomFile);
        byte[]? kernal = ReadRom(ntsc ? NtscKernalRomFile : PalKernalRomFile);
        if (basic is null || kernal is null)
        {
            return null;
        }

        // The 3-plus-1 programs exist only in the Plus/4 and are optional: BASIC works without them.
        byte[]? low = plus4 ? ReadRom(FunctionLowRomFile) : null;
        byte[]? high = plus4 ? ReadRom(FunctionHighRomFile) : null;
        bool functions = low is not null && high is not null;
        try
        {
            return Plus4Machine.Create(new Plus4RomSet(basic, kernal, functions ? low : null, functions ? high : null),
                pal: !ntsc, ramKb: plus4 ? 64 : 16);
        }
        catch (ArgumentException)
        {
            // A file with the right size that is not this KERNAL has no keyboard tables.
            return null;
        }
    }

    private bool ReplaceUnsafe(string profileId)
    {
        if (Build(profileId) is not { } built)
        {
            return false;
        }

        SwapUnsafe(built, profileId);
        return true;
    }

    private void SwapUnsafe(BuiltMachine built, string profileId)
    {
        // Ends a recording and writes a changed disk before the old machine goes away.
        StopTapeUnsafe();
        if (_disk is not null)
        {
            Drive?.Eject();
        }

        _built = built;
        SelectedProfileId = profileId;
        HasFunctionRoms = profileId.StartsWith("plus4", StringComparison.Ordinal)
            && ReadRom(FunctionLowRomFile) is not null && ReadRom(FunctionHighRomFile) is not null;
        if (_disk is { } disk)
        {
            TryReinsert(() => Drive!.Insert(disk.Path, disk.Writable), () => _disk = null);
        }

        if (_tape is { } tape)
        {
            TryReinsert(() => Bus!.Tape.Insert(tape.Path, tape.Writable), () => _tape = null);
        }

        if (_cartridge is not null)
        {
            Bus!.Insert(_cartridge);
        }

        _pendingInput.Clear();
        TotalCycles = 0;
        BreakpointHit = false;
        _version++;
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
            Bus?.Tape.Stop();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file cannot be written right now. The recorder keeps the recording, so Stop can be retried.
        }
    }

    private byte PeekUnsafe(ushort address) => Bus?.Peek(address) ?? 0xFF;

    private void FeedInputUnsafe()
    {
        if (_built?.Devices["keyboard"] is not Plus4Keyboard keyboard)
        {
            return;
        }

        while (_pendingInput.TryPeek(out byte value) && keyboard.TryEnqueueInput(value))
        {
            _ = _pendingInput.Dequeue();
        }
    }
}
