using System.IO;
using System.Text;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Vic20.Services;

/// <summary>Contents of a <c>.v20state</c> file. Media in the drive and the recorder are not part of it.</summary>
public sealed record Vic20SaveState(int Version, string ProfileId, int RamBlocks, long TotalCycles, Dictionary<string, byte[]> Sections);

public sealed record Vic20TapeStatus(string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool IsWritable);

/// <summary>
/// Thread-safe host of the VIC-20: ROMs from the ignored <c>roms/vic20</c> folder, PAL/NTSC, RAM blocks, 1541 (KERNAL level),
/// Datasette, cartridge, joystick, VIC-I sound, debugger access and save states. Changing hardware builds a new machine
/// (a power cycle); the inserted disk, tape and cartridge stay in.
/// </summary>
public sealed class Vic20EmulatorSession : IRasterMachineSession, IDisposable
{
    public const string PalProfileId = "pal";
    public const string NtscProfileId = "ntsc";
    public const string BasicRomFile = "vic20-basic.901486-01.bin";
    public const string PalKernalRomFile = "vic20-kernal.901486-07.bin";
    public const string NtscKernalRomFile = "vic20-kernal.901486-06.bin";
    public const string CharacterRomFile = "vic20-characters.901460-03.bin";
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
    private IVic20Cartridge? _cartridge;
    private (string Path, bool Writable)? _disk;
    private (string Path, bool Writable)? _tape;
    private JoystickButtons _remoteJoystick;
    private long _version;
    private int _restoreFrames;

    public Vic20EmulatorSession()
        : this(FindLocalRom)
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public Vic20EmulatorSession(Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        SelectedProfileId = MissingRoms(PalProfileId).Count == 0 || MissingRoms(NtscProfileId).Count > 0 ? PalProfileId : NtscProfileId;
        _built = Build(SelectedProfileId, RamBlocks);
    }

    /// <summary>The joystick the user holds, read once per frame; null when there is no host controller.</summary>
    public Func<JoystickButtons>? HostJoystick { get; set; }

    public int FrameWidth => Vic20Bus.CanvasWidth;

    public int FrameHeight => Vic20Bus.CanvasHeight;

    public int FramesPerSecond => IsNtsc ? 60 : 50;

    public int ClockHz => IsNtsc ? Vic20Machine.NtscClockHz : Vic20Machine.PalClockHz;

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string SelectedProfileId { get; private set; }

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
    [
        new(PalProfileId, "VIC-20 PAL (6561)"),
        new(NtscProfileId, "VIC-20 NTSC (6560)"),
    ];

    /// <summary>Fitted RAM expansion blocks; the unexpanded machine has none.</summary>
    public Vic20RamBlocks RamBlocks { get; private set; }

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

    public string? CartridgeDescription => _cartridge is null ? null : $"{_cartridge.Name} • {_cartridge.Description}";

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

    private bool IsNtsc => SelectedProfileId == NtscProfileId;

    private Vic20Bus? Bus => (Vic20Bus?)_built?.Machine.Bus;

    private IFloppyDrive? Drive => ((FloppyDriveSet?)_built?.Devices["floppy"])?.Drives[0];

    public IReadOnlyList<string> MissingRoms(string profileId)
    {
        (string File, int Length)[] needed =
        [
            (BasicRomFile, Vic20RomSet.BasicSize),
            (profileId == NtscProfileId ? NtscKernalRomFile : PalKernalRomFile, Vic20RomSet.KernalSize),
            (CharacterRomFile, Vic20RomSet.ChargenSize),
        ];
        return [.. needed.Where(rom => ReadRom(rom.File, rom.Length) is null).Select(rom => rom.File)];
    }

    public bool SelectProfile(string profileId)
    {
        if (profileId is not (PalProfileId or NtscProfileId))
        {
            return false;
        }

        lock (_sync)
        {
            return ReplaceUnsafe(profileId, RamBlocks);
        }
    }

    /// <summary>Fits another set of RAM blocks and power cycles.</summary>
    public bool SetRamBlocks(Vic20RamBlocks blocks)
    {
        lock (_sync)
        {
            return blocks == RamBlocks || ReplaceUnsafe(SelectedProfileId, blocks);
        }
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            if (!ReplaceUnsafe(SelectedProfileId, RamBlocks))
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

    /// <summary>Presses the RESTORE key (wired to NMI through VIA1 CA1, not part of the keyboard matrix).</summary>
    public void PressRestore()
    {
        lock (_sync)
        {
            if (_built?.Devices["keyboard"] is Vic20Keyboard keyboard)
            {
                keyboard.SetRestore(true);
                _restoreFrames = 3;
            }
        }
    }

    /// <summary>The state set remotely (MCP) is held until replaced.</summary>
    public void SetJoystick(JoystickButtons buttons)
    {
        lock (_sync)
        {
            _remoteJoystick = buttons;
            Bus?.SetJoystick(1, buttons);
        }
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

            Bus!.SetJoystick(1, host | _remoteJoystick);
            if (_restoreFrames > 0 && --_restoreFrames == 0)
            {
                ((Vic20Keyboard)_built.Devices["keyboard"]).SetRestore(false);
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
        Vic20Bus? bus;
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
            Vic20Bus bus = Bus ?? throw new InvalidOperationException("There is no machine.");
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

    public Vic20TapeStatus ReadTapeStatus()
    {
        lock (_sync)
        {
            return Bus?.Tape is { } deck
                ? new Vic20TapeStatus(deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable)
                : new Vic20TapeStatus(null, CassetteMode.Stopped, default, default, false);
        }
    }

    /// <summary>Inserts a <c>.crt</c>, <c>.prg</c> or raw 4/8 KB <c>.bin</c>/<c>.a0</c> cartridge and resets the machine.</summary>
    public void InsertCartridge(string path)
    {
        CheckMedia(path, ".crt", ".prg", ".bin", ".a0");
        IVic20Cartridge cartridge = Vic20CartridgeLoader.Load(path);
        lock (_sync)
        {
            Vic20Bus bus = Bus ?? throw new InvalidOperationException("There is no machine.");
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

            return JsonSerializer.SerializeToUtf8Bytes(new Vic20SaveState(
                SaveStateVersion, SelectedProfileId, (int)RamBlocks, TotalCycles,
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
            Vic20SaveState? state = JsonSerializer.Deserialize<Vic20SaveState>(data);
            if (state is not { Version: SaveStateVersion, ProfileId: PalProfileId or NtscProfileId, Sections: not null }
                || state.RamBlocks is < 0 or > 15
                || state.TotalCycles < 0)
            {
                throw new InvalidDataException("Not a usable VIC-20 save state.");
            }

            lock (_sync)
            {
                if (_cartridge is not null)
                {
                    throw new InvalidDataException("Remove the cartridge before loading a state.");
                }

                BuiltMachine built = Build(state.ProfileId, (Vic20RamBlocks)state.RamBlocks)
                    ?? throw new InvalidDataException("The ROMs for this state are missing.");
                ((IMachineSnapshot)built.Machine.Cpu).RestoreSections(state.Sections);
                SwapUnsafe(built, state.ProfileId, (Vic20RamBlocks)state.RamBlocks);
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

    private static string? FindLocalRom(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "vic20", fileName);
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

    private byte[]? ReadRom(string fileName, int length)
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

    private BuiltMachine? Build(string profileId, Vic20RamBlocks blocks)
    {
        bool ntsc = profileId == NtscProfileId;
        byte[]? basic = ReadRom(BasicRomFile, Vic20RomSet.BasicSize);
        byte[]? kernal = ReadRom(ntsc ? NtscKernalRomFile : PalKernalRomFile, Vic20RomSet.KernalSize);
        byte[]? characters = ReadRom(CharacterRomFile, Vic20RomSet.ChargenSize);
        if (basic is null || kernal is null || characters is null)
        {
            return null;
        }

        try
        {
            return Vic20Machine.Create(new Vic20RomSet(basic, kernal, characters),
                ntsc ? Vic6560Standard.Ntsc : Vic6560Standard.Pal, ramBlocks: blocks);
        }
        catch (ArgumentException)
        {
            // A file with the right size that is not this KERNAL has no keyboard tables.
            return null;
        }
    }

    private bool ReplaceUnsafe(string profileId, Vic20RamBlocks blocks)
    {
        if (Build(profileId, blocks) is not { } built)
        {
            return false;
        }

        SwapUnsafe(built, profileId, blocks);
        return true;
    }

    private void SwapUnsafe(BuiltMachine built, string profileId, Vic20RamBlocks blocks)
    {
        // Ends a recording and writes a changed disk before the old machine goes away.
        StopTapeUnsafe();
        if (_disk is not null)
        {
            Drive?.Eject();
        }

        _built = built;
        SelectedProfileId = profileId;
        RamBlocks = blocks;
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
        _restoreFrames = 0;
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
        if (_built?.Devices["keyboard"] is not Vic20Keyboard keyboard)
        {
            return;
        }

        while (_pendingInput.TryPeek(out byte value) && keyboard.TryEnqueueInput(value))
        {
            _ = _pendingInput.Dequeue();
        }
    }
}
