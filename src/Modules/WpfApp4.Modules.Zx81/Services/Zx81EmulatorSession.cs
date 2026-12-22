using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.ZxCassette;
using WpfApp4.Emu.Machines.Zx81;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx81.Services;

/// <summary>State of the cassette deck, for the panel and the MCP status.</summary>
public readonly record struct ZxCassetteState(
    bool HasTape,
    bool IsPlaying,
    bool IsRecording,
    string? TapeName,
    double ProgressPercent,
    bool HasUnsavedRecording);

/// <summary>
/// Thread-safe host wrapper around <see cref="Zx81Machine"/>'s built machine: lazy ROM discovery,
/// frame stepping across the NMI/R-wrap-driven video loop, the cassette deck (<c>.p</c>/<c>.p81</c>
/// images), memory profiles (1 KB, 16 KB, Memopak-class 56 KB) and save states. Without a ROM the
/// machine shows a clear "missing ROM" state instead of crashing.
/// </summary>
public sealed class Zx81EmulatorSession : IRasterMachineSession, IMediaHolder, IDisposable
{
    private const int MaxStateBytes = 4 * 1024 * 1024;
    public const string Profile1K = "zx81-1k";
    public const string Profile16K = "zx81-16k";
    public const string Profile56K = "zx81-56k";
    public const string RomFolder = "zx81";
    public const string RomFileName = "zx81.rom";
    public const int RomSize = Zx81Bus.RomSize;
    /// <summary>The media slot of the cassette deck (<see cref="MediaUse.Slot"/>).</summary>
    public const string TapeSlot = "tape";

    private static readonly JsonSerializerOptions StateOptions = new() { IncludeFields = true };

    private readonly Lock _sync = new();

    /// <summary>Frames a key is held: the ROM scans the matrix once a frame, two frames is enough
    /// to be seen.</summary>
    private const int KeyHoldFrames = 2;

    /// <summary>Frames of quiet after a release: the ZX81 redraws the whole edit line after every
    /// accepted key and drops a key that arrives while it is still drawing.</summary>
    private const int KeySettleFrames = 8;
    private readonly HashSet<uint> _breakpoints = [];
    private readonly ILocalizationService _localization;
    private BuiltMachine? _built;
    private Zx81Bus? _bus;
    private CpuZ80? _cpu;
    private long _totalCycles;
    private string _selectedProfileId = Profile1K;
    private string? _mountedTapePath;
    private ZxCassetteTape? _tapeCarry;
    private MediaFileVersion? _tapeVersion;
    private bool _tapeDirty;
    private bool TapeDirtyUnsafe => _tapeCarry is not null && (_tapeDirty || _bus?.Tape.HasUnsavedRecording == true);

    public Zx81EmulatorSession(ILocalizationService localization)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        Profiles =
        [
            new EmulatorProfileInfo(Profile1K, localization.GetString("Zx81_Profile1K")),
            new EmulatorProfileInfo(Profile16K, localization.GetString("Zx81_Profile16K")),
            new EmulatorProfileInfo(Profile56K, localization.GetString("Zx81_Profile56K")),
        ];
        UpdateRomProbeStatus();
        MediaLocks.Register(this);
    }

    public void Dispose()
    {
        MediaLocks.Unregister(this);
    }

    /// <summary>The cassette image file, if one is in the deck; the deck writes it back on eject.</summary>
    public string? MountedTapePath
    {
        get { lock (_sync) return _mountedTapePath; }
    }

    /// <summary>True when a ROM SAVE recorded something that is not written back yet.</summary>
    public bool HasUnsavedTape
    {
        get { lock (_sync) return TapeDirtyUnsafe; }
    }

    public int FrameWidth => Zx81Display.Width;

    public int FrameHeight => Zx81Display.Height;

    public int FramesPerSecond => Zx81Machine.FrameRate;

    public int ClockHz => Zx81Machine.ClockHz;

    public string CpuArchitecture => "Zilog Z80";

    public long TotalCycles
    {
        get { lock (_sync) return _totalCycles; }
    }

    public bool BreakpointHit { get; private set; }

    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("system", ["zx81/zx81.rom"])];
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path, 8);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }

    public string SelectedProfileId
    {
        get { lock (_sync) return _selectedProfileId; }
    }

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROM";

    public bool IsInitialized
    {
        get { lock (_sync) return _built is not null; }
    }

    public bool EnsureInitialized()
    {
        lock (_sync)
        {
            return EnsureInitializedUnsafe();
        }
    }

    /// <summary>Switches the memory profile; the machine is rebuilt from scratch (clean RAM, clean
    /// CPU) with the new map on its next use. The cassette stays in the deck.</summary>
    public bool SelectProfile(string profileId)
    {
        lock (_sync)
        {
            string normalized = NormalizeProfile(profileId);
            if (normalized.Length == 0 || normalized == _selectedProfileId)
            {
                return normalized.Length > 0;
            }

            TakeTapeBackUnsafe();
            _selectedProfileId = normalized;
            _built = null;
            _bus = null;
            _cpu = null;
            _totalCycles = 0;
            return true;
        }
    }

    /// <summary>Profile id → RAM size; an unknown id normalizes to empty (rejected).</summary>
    private static string NormalizeProfile(string? profileId) => profileId?.Trim().ToLowerInvariant() switch
    {
        Profile1K => Profile1K,
        Profile16K => Profile16K,
        Profile56K => Profile56K,
        _ => string.Empty,
    };

    private static int ProfileRamBytes(string profileId) => profileId switch
    {
        Profile16K => Zx81Bus.Ram16K,
        Profile56K => Zx81Bus.Ram56K,
        _ => Zx81Bus.RamSize,
    };

    public void PowerCycle()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            _totalCycles = 0;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            _totalCycles = 0;
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (_breakpoints.Count == 0)
            {
                _ = _built!.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
                _totalCycles = _built.Machine.TotalCpuCycles;
                return false;
            }

            long frameCycles = 0;
            long frameBudget = Zx81Machine.FrameCycles;
            while (frameCycles < frameBudget)
            {
                RunResult stepResult = _built!.Machine.Run(1, CancellationToken.None);
                if (stepResult.CyclesExecuted <= 0)
                {
                    break;
                }

                frameCycles += stepResult.CyclesExecuted;
                if (_breakpoints.Contains(_cpu!.ProgramCounter))
                {
                    BreakpointHit = true;
                    break;
                }
            }

            _totalCycles = _built!.Machine.TotalCpuCycles;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _ = _built!.Machine.RunInstruction();
            _totalCycles = _built.Machine.TotalCpuCycles;
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("ZX81 framebuffer must be 256x192.", nameof(bgra));
        }

        lock (_sync)
        {
            if (_bus is null)
            {
                return false;
            }

            long version = _bus.Display.Version;
            if (lastVersion == version)
            {
                return false;
            }

            _ = _bus.Display.CopyFrameTo(bgra);
            lastVersion = version;
            return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidOperationException("The ZX81 machine cannot be built without its ROM.");
            }

            return JsonSerializer.SerializeToUtf8Bytes(_bus!.CaptureState(_totalCycles), StateOptions);
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes)
        {
            throw new InvalidDataException("ZX81 save state is too large.");
        }

        Zx81MachineState? state;
        try
        {
            state = JsonSerializer.Deserialize<Zx81MachineState>(data, StateOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a ZX81 save state.", ex);
        }

        if (state is null || !state.IsValid)
        {
            throw new InvalidDataException("Not a ZX81 save state.");
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidDataException("The ZX81 machine cannot be built without its ROM.");
            }

            _bus!.RestoreState(state);
            _totalCycles = state.TotalCycles;
            BreakpointHit = false;
        }
    }

    /// <summary>Types BASIC into the machine through its own keyboard matrix. Returns false when the
    /// text cannot be expressed on the ZX81 keyboard (a literal letter at the start of a line, for
    /// instance) or when there is no ROM to drive.</summary>
    public bool TypeText(string text)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || _built is null || _bus is null)
            {
                return false;
            }

            if (!Zx81KeyboardMap.TryPlan(text, out List<Zx81KeyStroke> plan))
            {
                return false;
            }

            foreach (Zx81KeyStroke stroke in plan)
            {
                PressUnsafe(stroke);
            }

            return true;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || _bus is null)
            {
                return string.Empty;
            }

            return Zx81ScreenText.ReadDisplayFile(_bus);
        }
    }

    /// <summary>Presses one matrix key for the on-screen keyboard: the same hold-and-release the
    /// command bar uses, so the ROM's own scan sees it. False for a position outside the 8×5 matrix
    /// or without a ROM.</summary>
    public bool PressKey(int row, int column)
    {
        if (row is < 0 or > 7 || column is < 0 or > 4)
        {
            return false;
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || _built is null || _bus is null)
            {
                return false;
            }

            PressUnsafe(new Zx81KeyStroke((byte)row, (byte)column));
            return true;
        }
    }

    /// <summary>Holds or releases one matrix key: the on-screen keyboard's SHIFT latch stays down
    /// between presses exactly like a finger on the real keyboard.</summary>
    public bool HoldKey(int row, int column, bool pressed)
    {
        if (row is < 0 or > 7 || column is < 0 or > 4)
        {
            return false;
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || _bus is null)
            {
                return false;
            }

            _bus.Keyboard.SetKey((byte)row, (byte)column, pressed);
            return true;
        }
    }

    /// <summary>Presses one matrix key (holding CAPS SHIFT when the stroke asks for it) and lets the
    /// ROM's own keyboard scan see it for a few frames.</summary>
    private void PressUnsafe(Zx81KeyStroke stroke)
    {
        Zx81Keyboard keyboard = _bus!.Keyboard;
        if (stroke.Shift)
        {
            keyboard.SetKey(Zx81KeyboardMap.ShiftRow, Zx81KeyboardMap.ShiftColumn, pressed: true);
        }

        keyboard.SetKey(stroke.Row, stroke.Column, pressed: true);
        StepFramesUnsafe(KeyHoldFrames);
        keyboard.SetKey(stroke.Row, stroke.Column, pressed: false);
        if (stroke.Shift)
        {
            keyboard.SetKey(Zx81KeyboardMap.ShiftRow, Zx81KeyboardMap.ShiftColumn, pressed: false);
        }

        StepFramesUnsafe(KeySettleFrames);
    }

    private void StepFramesUnsafe(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _ = _built!.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
        }

        _totalCycles = _built!.Machine.TotalCpuCycles;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (_cpu is null)
            {
                return [];
            }

            return
            [
                new("AF", unchecked((uint)_cpu.GetRegister("AF")), 16),
                new("BC", unchecked((uint)_cpu.GetRegister("BC")), 16),
                new("DE", unchecked((uint)_cpu.GetRegister("DE")), 16),
                new("HL", unchecked((uint)_cpu.GetRegister("HL")), 16),
                new("AF'", unchecked((uint)_cpu.GetRegister("AF'")), 16),
                new("BC'", unchecked((uint)_cpu.GetRegister("BC'")), 16),
                new("DE'", unchecked((uint)_cpu.GetRegister("DE'")), 16),
                new("HL'", unchecked((uint)_cpu.GetRegister("HL'")), 16),
                new("IX", unchecked((uint)_cpu.GetRegister("IX")), 16),
                new("IY", unchecked((uint)_cpu.GetRegister("IY")), 16),
                new("SP", unchecked((uint)_cpu.GetRegister("SP")), 16),
                new("PC", unchecked((uint)_cpu.GetRegister("PC")), 16),
                new("I", unchecked((uint)_cpu.GetRegister("I")), 8),
                new("R", unchecked((uint)_cpu.GetRegister("R")), 8),
                new("IFF1", unchecked((uint)_cpu.GetRegister("IFF1")), 1),
                new("IFF2", unchecked((uint)_cpu.GetRegister("IFF2")), 1),
                new("IM", unchecked((uint)_cpu.GetRegister("IM")), 2)
            ];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return [];
        }

        lock (_sync)
        {
            byte[] buffer = new byte[length];
            if (_bus is null)
            {
                return buffer;
            }

            for (int i = 0; i < length; i++)
            {
                buffer[i] = _bus.Read((address + (uint)i) & 0xFFFF);
            }

            return buffer;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        if (instructionCount == 0)
        {
            return string.Empty;
        }

        lock (_sync)
        {
            if (_bus is null)
            {
                return string.Empty;
            }

            Zx81Bus bus = _bus;
            return DisassemblerZ80.Disassemble(addr => bus.Read(addr & 0xFFFFu), (ushort)address, instructionCount);
        }
    }

    public bool ToggleBreakpoint(uint address)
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

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            if (_breakpoints.Count == 0)
            {
                return [];
            }

            uint[] sorted = [.. _breakpoints];
            Array.Sort(sorted);
            return sorted;
        }
    }

    /// <summary>Presses or releases a key in the 8×5 matrix; rows 0-7, columns 0-4.</summary>
    public void SetKey(int row, int column, bool pressed)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _bus!.Keyboard.SetKey(row, column, pressed);
        }
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        byte[]? romBytes = TryReadRom();
        if (romBytes is null)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROM";
            return false;
        }

        _built = Zx81Machine.Create(romBytes, ProfileRamBytes(_selectedProfileId));
        _bus = (Zx81Bus)_built.Machine.Bus;
        _cpu = _bus.Cpu;
        if (_tapeCarry is not null)
        {
            // The tape survives the profile switch; the deck's motor is the pump's (the PC range),
            // so no play call here — unlike the ZX80, whose user keeps the deck rolling.
            _bus.Tape.LoadFrom(_tapeCarry);
        }

        HasValidRoms = true;
        RomSourceDescription = RomFileName;
        _totalCycles = 0;
        return true;
    }

    private void UpdateRomProbeStatus()
    {
        string? romPath = FindRomFile(RomFolder, RomFileName);
        if (IsValidRomFile(romPath, RomSize))
        {
            HasValidRoms = true;
            RomSourceDescription = RomFileName;
            return;
        }

        HasValidRoms = false;
        RomSourceDescription = "Missing ROM";
    }

    /// <summary>Walks up from the app directory looking for <c>roms/&lt;subFolder&gt;/&lt;fileName&gt;</c>;
    /// the same search the ZX80 and ZX Spectrum sessions use.</summary>
    internal static string? FindRomFile(string subFolder, string fileName)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "roms", subFolder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    // ---- Cassette deck ----

    /// <summary>Inserts a <c>.p</c>/<c>.p81</c> cassette image under the media lock; the deck may
    /// write the file back (a ROM SAVE records onto it), so a read-only file guards it.</summary>
    public bool LoadTape(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            try
            {
                string fullPath = Path.GetFullPath(path);
                MediaLocks.Claim(this, TapeSlot, fullPath, writable: true);
                byte[] data = File.ReadAllBytes(fullPath);
                ZxCassetteTape tape = ZxCassetteTape.ParseZx81(Path.GetFileName(fullPath), data);
                InsertTapeUnsafe(fullPath, tape, writable: !new FileInfo(fullPath).IsReadOnly);
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = new Zx81Error(MediaInUseException.MessageKey, Path.GetFileName(path));
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = new Zx81Error("Zx81_ErrorBadTape", Path.GetFileName(path));
                return false;
            }
        }
    }

    /// <summary>Inserts tape bytes without a file (tests, MCP flows that pass raw data).</summary>
    public bool LoadTapeBytes(string name, ReadOnlySpan<byte> data)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            try
            {
                ZxCassetteTape tape = ZxCassetteTape.ParseZx81(name, data);
                InsertTapeUnsafe(name, tape, writable: false);
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                LastError = new Zx81Error("Zx81_ErrorBadTape", name);
                return false;
            }
        }
    }

    public bool TapePlay()
    {
        lock (_sync)
        {
            if (_tapeCarry is null)
            {
                return false;
            }

            if (EnsureInitializedUnsafe())
            {
                _bus!.Tape.Play();
            }

            return true;
        }
    }

    public bool TapeRecord()
    {
        lock (_sync)
        {
            if (_tapeCarry is null)
            {
                return false;
            }

            if (!_tapeWritable)
            {
                LastError = new Zx81Error("Zx81_ErrorTapeWriteProtected", Path.GetFileName(_mountedTapePath ?? string.Empty));
                return false;
            }

            if (EnsureInitializedUnsafe())
            {
                _bus!.Tape.Record();
            }

            return true;
        }
    }

    public bool TapeStop()
    {
        lock (_sync)
        {
            _bus?.Tape.Stop();
            return true;
        }
    }

    public bool TapeRewind()
    {
        lock (_sync)
        {
            if (_tapeCarry is null)
            {
                return false;
            }

            if (EnsureInitializedUnsafe())
            {
                _bus!.Tape.Rewind();
            }

            return true;
        }
    }

    /// <summary>Writes a pending recording back and takes the tape out.</summary>
    public bool TapeEject()
    {
        lock (_sync)
        {
            LastError = null;
            try
            {
                FlushTapeUnsafe();
                _bus?.Tape.Eject();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = new Zx81Error("Zx81_ErrorFileIo", Path.GetFileName(_mountedTapePath ?? string.Empty));
                return false;
            }

            return true;
        }
    }

    public ZxCassetteState GetTapeState()
    {
        lock (_sync)
        {
            if (_tapeCarry is null)
            {
                return default;
            }

            ZxCassetteTape deck = _bus?.Tape ?? _tapeCarry;
            double percent = deck.LengthTicks > 0 ? Math.Clamp(deck.PositionTicks * 100.0 / deck.LengthTicks, 0.0, 100.0) : 0.0;
            return new ZxCassetteState(deck.HasTape, deck.MotorRunning, deck.IsRecording, deck.TapeName, percent, TapeDirtyUnsafe);
        }
    }

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                // A tape loaded from bytes has a name only, not a file.
                string? tapePath = _mountedTapePath;
                return tapePath is not null && Path.IsPathFullyQualified(tapePath)
                    ? [new MediaUse(TapeSlot, tapePath, _tapeWritable)]
                    : [];
            }
        }
    }

    private bool _tapeWritable;

    /// <summary>Installs the parsed image: the live deck (or the carry until the machine exists).</summary>
    private void InsertTapeUnsafe(string path, ZxCassetteTape tape, bool writable)
    {
        _tapeCarry = tape;
        _mountedTapePath = path;
        _tapeWritable = writable;
        _tapeVersion = writable ? MediaFileVersion.Of(path) : null;
        _tapeDirty = false;
        if (EnsureInitializedUnsafe())
        {
            _bus!.Tape.LoadFrom(tape);
        }
    }

    /// <summary>Writes a pending recording back through <see cref="MediaFileVersion"/> (never over a
    /// file changed outside) and clears the dirty flag. Does nothing for a byte-only tape.</summary>
    private void FlushTapeUnsafe()
    {
        ZxCassetteTape? deck = _bus?.Tape ?? _tapeCarry;
        string? tapePath = _mountedTapePath;
        if (deck is null || !TapeDirtyUnsafe || tapePath is null || !Path.IsPathFullyQualified(tapePath))
        {
            _tapeCarry = null;
            _mountedTapePath = null;
            _tapeVersion = null;
            _tapeDirty = false;
            return;
        }

        if (_bus?.Tape is { } live)
        {
            live.Stop();
            _tapeCarry = new ZxCassetteTape();
            _tapeCarry.LoadFrom(live);
            deck = _tapeCarry;
        }

        byte[] image = deck.SaveCapture();
        string target = _tapeVersion!.PathToWrite(tapePath);
        string temp = target + ".tmp";
        File.WriteAllBytes(temp, image);
        File.Move(temp, target, overwrite: true);
        _tapeVersion.Wrote(tapePath, target);
        _tapeDirty = false;
        _tapeCarry = null;
        _mountedTapePath = null;
        _tapeVersion = null;
    }

    /// <summary>Before a rebuild: pull the live deck's pulses into the carry, so the tape (and any
    /// recording in it) survives the machine swap.</summary>
    private void TakeTapeBackUnsafe()
    {
        if (_tapeCarry is not null && _bus?.Tape is { } live)
        {
            _tapeDirty = TapeDirtyUnsafe;
            live.Stop();
            ZxCassetteTape carried = new();
            carried.LoadFrom(live);
            _tapeCarry = carried;
        }
    }

    /// <summary>The session's last error as a localizable record (the media-lock rejection, a bad image, file I/O).</summary>
    public Zx81Error? LastError { get; private set; }

    /// <summary>Test hook: replaces the ROM probe with an in-memory image (null = no ROM).</summary>
    internal void SetRomForTests(byte[]? rom)
    {
        lock (_sync)
        {
            _built = null;
            _bus = null;
            _cpu = null;
            _romForTests = rom;
            HasValidRoms = rom is not null;
            RomSourceDescription = rom is null ? "Missing ROM" : RomFileName;
        }
    }

    private byte[]? _romForTests;

    private byte[]? TryReadRom()
    {
        byte[]? rom = _romForTests;
        if (rom is not null)
        {
            return rom;
        }

        string? path = FindRomFile(RomFolder, RomFileName);
        if (!IsValidRomFile(path, RomSize))
        {
            return null;
        }

        try
        {
            byte[] data = File.ReadAllBytes(path!);
            return data.Length == RomSize ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool IsValidRomFile(string? path, int expectedSize)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        return new FileInfo(path).Length == expectedSize;
    }
}
