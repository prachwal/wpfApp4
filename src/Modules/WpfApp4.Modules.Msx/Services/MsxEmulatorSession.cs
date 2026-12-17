using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Machines.Msx;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Msx.Services;

/// <summary>
/// Describes a selectable MSX1 BIOS + optional disk ROM hardware configuration.
/// </summary>
public sealed record MsxBiosProfile(string Id, string DisplayName, string BiosFileName, string? DiskRomFileName);

/// <summary>
/// Thread-safe host wrapper around <see cref="MsxMachine"/> managing lazy ROM discovery,
/// 60 Hz NTSC frame stepping, double-buffered BGRA frame publishing, AY-3-8910 audio streaming,
/// floppy disk / cartridge peripherals, keyboard input, joysticks, and VRAM text readout.
/// </summary>
public sealed partial class MsxEmulatorSession : IMediaHolder, IDisposable, IWavRecordingSession, IMachineDebugSession
{
    public const int CyclesPer60HzFrame = MsxModel.CyclesPerFrame;
    public const int FrameWidth = Tms9918a.FrameWidth;
    public const int FrameHeight = Tms9918a.FrameHeight;

    private const int BiosSize32K = 32 * 1024;
    private const int BiosSize48K = 48 * 1024;
    private const int DiskRomSize16K = 16 * 1024;

    public static IReadOnlyList<MsxBiosProfile> AvailableBiosProfiles { get; } =
    [
#if MSX2
        new("cbios-msx2", "C-BIOS MSX2 (Logo + Cartridges)", "cbios_main_msx2.rom", null),
#else
        new("cbios", "C-BIOS 0.29 (Logo + Cartridges)", "cbios_msx1_br.rom", null),
        new("vg8020-disk", "Philips VG-8020 (BASIC + Disk)", "vg8020_basic-bios1.rom", "cf-3300_disk.rom"),
        new("vg8020", "Philips VG-8020 (BASIC)", "vg8020_basic-bios1.rom", null),
        new("cf3300-disk", "National CF-3300 + Disk", "cf-3300_basic-bios1.rom", "cf-3300_disk.rom"),
        new("vg8010", "Philips VG-8010", "vg8010_basic-bios1.rom", null)
#endif
    ];

    private readonly object _sync = new();
    private readonly object _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly MsxPrinter _printer = new();
    private readonly MsxCassetteDeck _cassette = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private BuiltMachine? _built;
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;

    public MsxEmulatorSession()
    {
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinter, () => new LineEndingFilter());
        _printerHost.Changed += OnPrinterHostChanged;
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
        UpdateRomProbeStatus();
    }

    public MsxBiosProfile SelectedBiosProfile { get; private set; } = AvailableBiosProfiles[0];

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROMs";

    public bool HasFloppyController { get; private set; }

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string? MountedDiskPath { get; private set; }

    public string? MountedCartridgePath { get; private set; }

    public string? LoadedTapePath { get; private set; }

    public bool HasTapeLoaded => _cassette.HasTape;

    public bool IsTapePlaying => _cassette.IsPlaying;

    public int TapeBlockCount => _cassette.BlockCount;

    public string? TapeName => _cassette.TapeName;

    public MsxCassetteDeck CassetteDeck => _cassette;

    public string? LastError { get; private set; }

    public bool IsInitialized
    {
        get
        {
            lock (_sync)
            {
                return _built is not null;
            }
        }
    }

    public int AudioSampleRate
    {
        get
        {
            lock (_sync)
            {
                if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IAudioStreamSource source)
                {
                    return source.SampleRate;
                }

                return Ay38910.SampleRateHz;
            }
        }
    }

    public bool EnsureInitialized()
    {
        lock (_sync)
        {
            return EnsureInitializedUnsafe();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            _cassette.Reset();
            TotalCycles = 0;
            BreakpointHit = false;
            PublishFrameUnsafe();
        }
    }

    public void Reconfigure(MsxBiosProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        lock (_sync)
        {
            SelectedBiosProfile = profile;
            LastError = null;
            _built = null;
            MountedDiskPath = null;
            MountedCartridgePath = null;
            _cassette.Eject();
            LoadedTapePath = null;
            TotalCycles = 0;
            BreakpointHit = false;

            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            TotalCycles = 0;
            PublishFrameUnsafe();
        }
    }

    public bool StepAndPublishFrame()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            BreakpointHit = false;
            if (_breakpoints.Count == 0)
            {
                RunResult result = _built!.Machine.Run(CyclesPer60HzFrame, CancellationToken.None);
                TotalCycles += result.CyclesExecuted;
                PublishFrameUnsafe();
                return result.Reason == StopReason.BreakpointHit;
            }

            long cycles = 0;
            while (cycles < CyclesPer60HzFrame)
            {
                RunResult step = _built!.Machine.Run(1, CancellationToken.None);
                if (step.CyclesExecuted <= 0)
                {
                    break;
                }

                cycles += step.CyclesExecuted;
                TotalCycles += step.CyclesExecuted;
                if (_breakpoints.Contains((ushort)_built.Machine.Cpu.ProgramCounter))
                {
                    BreakpointHit = true;
                    break;
                }
            }

            PublishFrameUnsafe();
            return BreakpointHit;
        }
    }

    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (_built is null || _built.Machine.Cpu is not IDebuggableCpu cpu)
            {
                return [];
            }

            return
            [
                new("AF", unchecked((uint)cpu.GetRegister("AF")), 16),
                new("BC", unchecked((uint)cpu.GetRegister("BC")), 16),
                new("DE", unchecked((uint)cpu.GetRegister("DE")), 16),
                new("HL", unchecked((uint)cpu.GetRegister("HL")), 16),
                new("AF'", unchecked((uint)cpu.GetRegister("AF'")), 16),
                new("BC'", unchecked((uint)cpu.GetRegister("BC'")), 16),
                new("DE'", unchecked((uint)cpu.GetRegister("DE'")), 16),
                new("HL'", unchecked((uint)cpu.GetRegister("HL'")), 16),
                new("IX", unchecked((uint)cpu.GetRegister("IX")), 16),
                new("IY", unchecked((uint)cpu.GetRegister("IY")), 16),
                new("SP", unchecked((uint)cpu.GetRegister("SP")), 16),
                new("PC", unchecked((uint)cpu.GetRegister("PC")), 16),
                new("I", unchecked((uint)cpu.GetRegister("I")), 8),
                new("R", unchecked((uint)cpu.GetRegister("R")), 8),
                new("IFF1", unchecked((uint)cpu.GetRegister("IFF1")), 1),
                new("IFF2", unchecked((uint)cpu.GetRegister("IFF2")), 1),
                new("IM", unchecked((uint)cpu.GetRegister("IM")), 2)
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
            if (_built is null)
            {
                return [];
            }

            IBus bus = _built.Machine.Bus;
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = bus.Read(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        lock (_sync)
        {
            if (_built is null || instructionCount == 0)
            {
                return string.Empty;
            }

            IBus bus = _built.Machine.Bus;
            return DisassemblerZ80.Disassemble(addr => bus.Read(addr), (ushort)address, instructionCount);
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

            RunResult result = _built!.Machine.Run(1, CancellationToken.None);
            TotalCycles += result.CyclesExecuted;
            PublishFrameUnsafe();
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            bool added = _breakpoints.Add((ushort)address);
            if (!added)
            {
                _ = _breakpoints.Remove((ushort)address);
            }

            return added;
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
            return [.. _breakpoints.Order().Select(static address => (uint)address)];
        }
    }

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public MsxSaveState CaptureSaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidOperationException("MSX emulator is not initialized.");
            }

            CpuSnapshot cpu = _built!.Machine.Cpu.Capture();
            MsxBus bus = (_built.Devices["bus"] as MsxBus)
                ?? throw new InvalidOperationException("MSX bus is unavailable.");

            return new MsxSaveState(
                MsxSaveState.CurrentVersion,
                SelectedBiosProfile.Id,
                TotalCycles,
                cpu,
                bus.Memory.CaptureState(),
                bus.Vdp.CaptureState(),
                bus.Ay.CaptureState(),
                bus.CaptureState(), bus.Vdp2?.CaptureState());
        }
    }

    public void RestoreSaveState(MsxSaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(state.BiosProfileId))
            {
                MsxBiosProfile? profile = AvailableBiosProfiles.FirstOrDefault(
                    p => string.Equals(p.Id, state.BiosProfileId, StringComparison.OrdinalIgnoreCase));
                if (profile is not null && !Equals(profile, SelectedBiosProfile))
                {
                    SelectedBiosProfile = profile;
                    _built = null;
                    MountedDiskPath = null;
                    MountedCartridgePath = null;
                }
            }

            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidOperationException("MSX emulator is not initialized.");
            }

            MsxBus bus = (_built!.Devices["bus"] as MsxBus)
                ?? throw new InvalidOperationException("MSX bus is unavailable.");

            if ((bus.Vdp2 is null) != (state.Vdp2 is null))
                throw new InvalidDataException("Save state belongs to another MSX model.");
            bus.Memory.RestoreState(state.Memory);
            bus.Vdp.RestoreState(state.Vdp);
            if (state.Vdp2 is not null) bus.Vdp2!.RestoreState(state.Vdp2);
            bus.Ay.RestoreState(state.Ay);
            bus.RestoreState(state.Bus);
            _built.Machine.Cpu.Restore(state.Cpu);
            TotalCycles = state.TotalCycles;
            BreakpointHit = false;
            PublishFrameUnsafe();
        }
    }

    public bool TryCopyLatestFrameForCapture(out uint[] pixels, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_frontWidth <= 0 || _frontHeight <= 0 || _frontBuffer.Length < _frontWidth * _frontHeight)
            {
                pixels = [];
                width = 0;
                height = 0;
                return false;
            }

            int pixelCount = _frontWidth * _frontHeight;
            pixels = new uint[pixelCount];
            Array.Copy(_frontBuffer, pixels, pixelCount);
            width = _frontWidth;
            height = _frontHeight;
            return true;
        }
    }

    public bool TryCopyPublishedFrame(ref long lastVersion, ref uint[] destination, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_publishedFrameVersion == lastVersion || _frontWidth <= 0 || _frontHeight <= 0)
            {
                width = _frontWidth;
                height = _frontHeight;
                return false;
            }

            int pixelCount = _frontWidth * _frontHeight;
            if (destination.Length != pixelCount)
            {
                destination = new uint[pixelCount];
            }

            Array.Copy(_frontBuffer, destination, pixelCount);
            width = _frontWidth;
            height = _frontHeight;
            lastVersion = _publishedFrameVersion;
            return true;
        }
    }

    public int ReadAudioSamples(Span<short> destination)
    {
        IAudioStreamSource? source;
        lock (_sync)
        {
            source = _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev)
                ? dev as IAudioStreamSource
                : null;
        }

        if (source is null)
        {
            destination.Clear();
            return 0;
        }

        int read = source.ReadSamples(destination);
        if (read > 0 && _wavRecorder.IsRecording)
        {
            _wavRecorder.WriteSamples(destination[..read]);
        }

        return read;
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is MsxBus bus)
            {
                bus.SetJoystick(port, buttons);
            }
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is MsxBus bus
                ? bus.GetJoystick(port)
                : JoystickButtons.None;
        }
    }

    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("floppy", out IDevice? dev)
                || dev is not FloppyDriveSet set
                || driveIndex < 0
                || driveIndex >= set.Drives.Count)
            {
                LastError = "No floppy drive available without CF-3300 disk ROM.";
                return false;
            }

            try
            {
                MediaLocks.Claim(this, $"disk-{driveIndex}", path, writable: false);
                set.Drives[driveIndex].Insert(path, writable: false);
                MountedDiskPath = path;
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        lock (_sync)
        {
            LastError = null;
            if (_built is null
                || !_built.Devices.TryGetValue("floppy", out IDevice? dev)
                || dev is not FloppyDriveSet set
                || driveIndex < 0
                || driveIndex >= set.Drives.Count)
            {
                return false;
            }

            set.Drives[driveIndex].Eject();
            MountedDiskPath = null;
            return true;
        }
    }

    public bool LoadCartridge(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("bus", out IDevice? dev) || dev is not MsxBus bus)
            {
                return false;
            }

            try
            {
                IMsxCartridge cart = MsxCartridgeImage.Load(path);
                bus.Insert(cart);
                MountedCartridgePath = path;
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectCartridge()
    {
        lock (_sync)
        {
            LastError = null;
            if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not MsxBus bus)
            {
                return false;
            }

            bus.Eject();
            MountedCartridgePath = null;
            return true;
        }
    }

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
                MediaLocks.Claim(this, "tape", path, writable: false);
                byte[] data = File.ReadAllBytes(path);
                _cassette.Load(Path.GetFileName(path), data);
                LoadedTapePath = path;
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool TapePlay()
    {
        lock (_sync)
        {
            LastError = null;
            return _cassette.Play();
        }
    }

    public bool TapeStop()
    {
        lock (_sync)
        {
            LastError = null;
            return _cassette.Stop();
        }
    }

    public bool TapeRewind()
    {
        lock (_sync)
        {
            LastError = null;
            return _cassette.Rewind();
        }
    }

    public bool TapeEject()
    {
        lock (_sync)
        {
            LastError = null;
            bool ejected = _cassette.Eject();
            if (ejected)
            {
                LoadedTapePath = null;
            }

            return ejected;
        }
    }

    public TResult WithFloppyDrive<TResult>(Func<IFloppyDrive?, TResult> action, int driveIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_sync)
        {
            IFloppyDrive? drive = _built is not null
                && _built.Devices.TryGetValue("floppy", out IDevice? dev)
                && dev is FloppyDriveSet set
                && driveIndex >= 0
                && driveIndex < set.Drives.Count
                ? set.Drives[driveIndex]
                : null;
            return action(drive);
        }
    }

    public TResult WithCartridge<TResult>(Func<IMsxCartridge?, TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_sync)
        {
            IMsxCartridge? cartridge = _built is not null
                && _built.Devices.TryGetValue("bus", out IDevice? dev)
                && dev is MsxBus bus
                ? bus.Cartridge
                : null;
            return action(cartridge);
        }
    }

    /// <summary>False when the text does not fit the keyboard queue; nothing of it is typed then.</summary>
    public bool TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        lock (_sync)
        {
            return !EnsureInitializedUnsafe() || !_built!.Devices.TryGetValue("keyboard", out IDevice? dev) || dev is not MsxKeyboard keyboard ||
                keyboard.TryEnqueueText([.. text.Select(static ch => ch == '\n' ? (byte)'\r' : (byte)(ch & 0x7F))]);
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not MsxBus bus)
            {
                return string.Empty;
            }

            int cols = bus.Columns;
            int rows = bus.Rows;
            if (cols <= 0 || rows <= 0)
            {
                return string.Empty;
            }

            byte[] buf = new byte[cols * rows];
            _ = bus.CopyTextCellsTo(buf);

            List<string> lines = new(rows);
            char[] rowChars = new char[cols];
            for (int r = 0; r < rows; r++)
            {
                int rowOffset = r * cols;
                for (int c = 0; c < cols; c++)
                {
                    byte b = buf[rowOffset + c];
                    rowChars[c] = b is >= 0x20 and <= 0x7E ? (char)b : ' ';
                }

                string line = new string(rowChars).TrimEnd();
                if (line.Length > 0)
                {
                    lines.Add(line);
                }
            }

            return string.Join('\n', lines);
        }
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        (string? biosFileName, byte[]? bios, string? diskRomFileName, byte[]? diskRom) = TryLoadRomSet(SelectedBiosProfile);
        if (biosFileName is null || bios is null)
        {
            HasValidRoms = false;
            HasFloppyController = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

#if MSX2
        byte[]? logo = TryReadDiskRom(FindRomFile("msx", "cbios_logo_msx2.rom"));
        byte[]? sub = TryReadDiskRom(FindRomFile("msx", "cbios_sub.rom"));
        if (logo is null || sub is null) return false;
        _built = MsxMachine.Create([.. bios, .. logo], printer: _printer, msx2SubRom: sub);
#else
        _built = MsxMachine.Create(bios, diskRom, printer: _printer);
#endif
        HasValidRoms = true;
        HasFloppyController = diskRom is not null;
        RomSourceDescription = diskRom is not null && diskRomFileName is not null
            ? $"{biosFileName} + {diskRomFileName}"
            : biosFileName;
        TotalCycles = 0;
        return true;
    }

    private void UpdateRomProbeStatus()
    {
        foreach (MsxBiosProfile candidate in GetCandidateProfiles(SelectedBiosProfile))
        {
            string? biosPath = FindRomFile("msx", candidate.BiosFileName);
            if (!IsValidBiosFile(biosPath))
            {
                continue;
            }
#if MSX2
            if (!IsValidDiskRomFile(FindRomFile("msx", "cbios_logo_msx2.rom"))
                || !IsValidDiskRomFile(FindRomFile("msx", "cbios_sub.rom"))) continue;
#endif

            bool hasDiskRom = !string.IsNullOrEmpty(candidate.DiskRomFileName)
                && IsValidDiskRomFile(FindRomFile("msx", candidate.DiskRomFileName));
            HasValidRoms = true;
            HasFloppyController = hasDiskRom;
            RomSourceDescription = hasDiskRom
                ? $"{candidate.BiosFileName} + {candidate.DiskRomFileName}"
                : candidate.BiosFileName;
            return;
        }

        HasValidRoms = false;
        HasFloppyController = false;
        RomSourceDescription = "Missing ROMs";
    }

    private static (string? BiosFileName, byte[]? Bios, string? DiskRomFileName, byte[]? DiskRom) TryLoadRomSet(MsxBiosProfile preferred)
    {
        foreach (MsxBiosProfile candidate in GetCandidateProfiles(preferred))
        {
            byte[]? bios = TryReadBios(FindRomFile("msx", candidate.BiosFileName));
            if (bios is null)
            {
                continue;
            }

            byte[]? diskRom = !string.IsNullOrEmpty(candidate.DiskRomFileName)
                ? TryReadDiskRom(FindRomFile("msx", candidate.DiskRomFileName))
                : null;
            return (
                candidate.BiosFileName,
                bios,
                diskRom is not null ? candidate.DiskRomFileName : null,
                diskRom);
        }

        return (null, null, null, null);
    }

    private static IEnumerable<MsxBiosProfile> GetCandidateProfiles(MsxBiosProfile preferred)
    {
        yield return preferred;
        if (string.Equals(preferred.Id, "cbios", StringComparison.OrdinalIgnoreCase))
        {
            yield return preferred with { BiosFileName = "cbios_main_msx1_br.rom" };
        }

        foreach (MsxBiosProfile fallback in AvailableBiosProfiles)
        {
            if (!string.Equals(fallback.BiosFileName, preferred.BiosFileName, StringComparison.OrdinalIgnoreCase))
            {
                yield return fallback;
            }
        }
    }

    private static bool IsValidBiosFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        long length = new FileInfo(path).Length;
        return length is BiosSize32K or BiosSize48K;
    }

    private static bool IsValidDiskRomFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        return new FileInfo(path).Length == DiskRomSize16K;
    }

    private static byte[]? TryReadBios(string? path)
    {
        if (!IsValidBiosFile(path))
        {
            return null;
        }

        try
        {
            byte[] data = File.ReadAllBytes(path!);
            return data.Length is BiosSize32K or BiosSize48K ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static byte[]? TryReadDiskRom(string? path)
    {
        if (!IsValidDiskRomFile(path))
        {
            return null;
        }

        try
        {
            byte[] data = File.ReadAllBytes(path!);
            return data.Length == DiskRomSize16K ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void PublishFrameUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not MsxBus bus)
        {
            return;
        }

        (int width, int height) = bus.FrameSize;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int pixelCount = width * height;
        if (_backBuffer.Length != pixelCount)
        {
            _backBuffer = new uint[pixelCount];
        }

        _ = bus.CopyFrameTo(_backBuffer);

        lock (_frameSwapLock)
        {
            (_frontBuffer, _backBuffer) = (_backBuffer, _frontBuffer);
            _frontWidth = width;
            _frontHeight = height;
            _publishedFrameVersion++;
        }
    }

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

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                if (_built is not null && _built.Devices.TryGetValue("floppy", out IDevice? floppies) && floppies is FloppyDriveSet set)
                {
                    for (int i = 0; i < set.Drives.Count; i++)
                    {
                        if (set.Drives[i].ImagePath is { } disk)
                        {
                            media.Add(new MediaUse($"disk-{i}", disk, set.Drives[i].IsWritable));
                        }
                    }
                }

                if (LoadedTapePath is { } tape)
                {
                    media.Add(new MediaUse("tape", tape, Writable: false));
                }

                return media;
            }
        }
    }

    public void Dispose()
    {
        _printerHost.Changed -= OnPrinterHostChanged;
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
