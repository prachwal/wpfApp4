using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga.Services;

internal readonly record struct AmigaJoystickInput(bool Up, bool Down, bool Left, bool Right, bool Fire, bool Fire2);

/// <summary>
/// A floppy as saved in a state: the file it came from, its write protection, its unsaved writes, the ADF bytes, the
/// SHA-256 of the file (null when the drive could no longer vouch for the file) and the insertion it belongs to. A load
/// writes to the file only when the file is still the one the state describes; otherwise the writes go to a conflict file.
/// </summary>
public sealed record AmigaDiskSave(string Path, bool Writable, bool Dirty, byte[] Contents, byte[]? FileHash = null, Guid? InsertId = null);

public sealed record AmigaSaveState(int Version, string ProfileId, long TotalCycles, AmigaMachineSnapshot Machine,
    AmigaDiskSave? Df0 = null, AmigaDiskSave? Df1 = null, long QueuedMouseX = 0, long QueuedMouseY = 0,
    AmigaTrapdoorModule? Trapdoor = null, AmigaZorroFastRamSize? SideFastRam = null, AmigaPcmciaCard? PcmciaCard = null,
    AmigaDiskSave? Df2 = null, AmigaDiskSave? Df3 = null, int ExternalFloppyDrives = 0);

/// <summary>
/// Scoped A500 session. Guest execution is disabled until a local Kickstart ROM is found. DF0 and DF1 hold ADF files; the
/// machine's floppy keeps the bytes, and the session keeps the file and what it last saw of it (<see cref="DiskSlot"/>).
/// </summary>
public sealed record AmigaUiDiskSlot(string? Path, bool Writable, bool UnsavedChanges, DriveActivity Activity);
public sealed record AmigaUiStatusSnapshot(
    int ExternalFloppyDriveCount,
    int ConnectedFloppyDrives,
    AmigaUiDiskSlot[] Disks,
    bool IsHdfSupported,
    string? HdfPath,
    bool IsDefaultHdfAvailable,
    string? LastError);

public sealed partial class AmigaEmulatorSession : IRasterMachineSession, IMediaHolder, IEmulatorDiskDrives, IWavRecordingSession, IStereoAudioStreamSource, IEmulatorPrinterNotifications, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private const int Drives = AmigaFloppy.DriveCount;
    private const string ErrorNotAdfKey = "Amiga_ErrorNotAdf", ErrorAdfSizeKey = "Amiga_ErrorAdfSize", ErrorNoDiskKey = "Amiga_ErrorNoDisk",
        ErrorStateReadOnlyKey = "Amiga_ErrorStateDiskReadOnly", ErrorNotStateKey = "Amiga_ErrorNotState", ErrorStateTooLargeKey = "Amiga_ErrorStateTooLarge";
    private readonly Lock _sync = new();
    private readonly Lock _wavLock = new();
    private readonly Lock _frameLock = new();
    private readonly uint[] _frontBuffer = new uint[AmigaProfile.Width * AmigaProfile.Height];
    private long _publishedFrameVersion;
    private volatile bool _guestPointerDrawn;
    private readonly HashSet<uint> _breakpoints = [];
    private readonly bool _useProfileRomLookup;
    private readonly Func<string?> _findRom;
    private readonly ILocalizationService _localization;
    private readonly ILogger _logger;
    private DiskSlot[] _disks = [new(), new(), new(), new()];
    private int _externalFloppyDrives;
    private string? _hdfPath;
    private byte[]? _hdfImage;
    private AmigaProfile _profile = AmigaProfile.All[0];
    private AmigaTrapdoorModule _trapdoor;
    private AmigaZorroFastRamSize _sideFastRam;
    private AmigaPcmciaCard _pcmciaCard;
    private AmigaParallelDevice _parallelDevice;
    private AmigaVideoOutputMode _videoOutputMode;
    private readonly PrinterHost _printerHost;
    private AmigaMachine _machine;
    private byte[] _rom;
    private bool _hasRom;
    private long _queuedMouseX, _queuedMouseY;
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly AmigaJoystickInput[] _remoteJoystick = new AmigaJoystickInput[2];
    private readonly AmigaJoystickInput[] _gamepadJoystick = new AmigaJoystickInput[2];
    private long _frameVersion;
    internal Func<int, AmigaJoystickInput>? HostGamepadForPort { get; set; }
    public event EventHandler? PrinterChanged;
    public SerialSocket SerialSocket { get; } = new();

    /// <summary>
    /// The file a drive holds. <see cref="Version"/> decides whether a write may overwrite it; <see cref="InsertId"/> names the
    /// insertion, so a state can tell that the slot it replaces is the very disk it saved.
    /// </summary>
    private sealed class DiskSlot
    {
        public string? Path;
        public bool Writable;
        public MediaFileVersion? Version;
        public Guid InsertId;
    }

    public AmigaEmulatorSession(ILocalizationService localization, ILogger<AmigaEmulatorSession> logger)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
        _logger = logger;
        _useProfileRomLookup = true;
        _findRom = () => FindLocalRom(_profile);
        _rom = LoadRom(out _hasRom); _machine = AmigaMachine.Create(_profile, _rom, a2091Rom: LoadA2091Rom(_profile));
        _machine.Bus.Custom.Paula.DynamicRateControlEnabled = true;
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinterFromHost);
        _printerHost.Changed += OnPrinterHostChanged;
        _machine.Bus.Floppy.ConnectedDrives = ConnectedFloppyDrivesUnsafe();
        ApplyDefaultHdfUnsafe();
        Profiles = [.. AmigaProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
        MediaLocks.Register(this);
    }
    internal AmigaEmulatorSession(ILocalizationService localization, Func<string?> findRom, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
        _logger = logger ?? NullLogger.Instance;
        _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _rom = LoadRom(out _hasRom); _machine = AmigaMachine.Create(_profile, _rom, a2091Rom: LoadA2091Rom(_profile));
        _machine.Bus.Custom.Paula.DynamicRateControlEnabled = true;
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinterFromHost);
        _printerHost.Changed += OnPrinterHostChanged;
        _machine.Bus.Floppy.ConnectedDrives = ConnectedFloppyDrivesUnsafe();
        ApplyDefaultHdfUnsafe();
        Profiles = [.. AmigaProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
        MediaLocks.Register(this);
    }
    public int FrameWidth => AmigaProfile.Width;
    public int FrameHeight => AmigaProfile.Height;
    public int FramesPerSecond => 50;
    public int ClockHz => _profile.CpuClockHz;
    public string CpuArchitecture
    {
        get
        {
            string cpu = _profile.CpuModel switch
            {
                M68kCpuModel.Mc68030 => "Motorola 68030",
                M68kCpuModel.Mc68ec030 => "Motorola 68EC030",
                M68kCpuModel.Mc68ec020 => "Motorola 68EC020",
                _ => "Motorola 68000"
            };
            string chipset = _profile.Chipset switch
            {
                AmigaChipset.Aga => "AGA",
                AmigaChipset.Ecs => "ECS",
                _ => "OCS"
            };
            return $"{cpu} + {chipset} custom chips";
        }
    }
    public uint MaximumDebugAddress => _profile.CpuModel >= M68kCpuModel.Mc68ec030 ? 0xFFFF_FFFFu : AmigaBus.AddressMask;
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public bool HasRom => _hasRom;
    public int SampleRate => _machine.Bus.Custom.Paula.SampleRate;
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public bool IsInterlaced => (Volatile.Read(ref _machine).Bus.Custom.Denise.Bplcon0 & 0x0004) != 0;
    public int ReadStereoSamples(Span<short> interleaved)
    {
        AmigaMachine machine = Volatile.Read(ref _machine);
        int read = machine.Bus.Custom.Paula.ReadStereoSamples(interleaved);
        if (read > 0)
        {
            lock (_wavLock)
            {
                if (_wavRecorder.IsRecording) _wavRecorder.WriteSamples(interleaved[..(read * 2)]);
            }
        }
        return read;
    }
    public int ReadSamples(Span<short> destination) => Volatile.Read(ref _machine).Bus.Custom.Paula.ReadSamples(destination);
    public void StartWavRecording(string filePath) { lock (_wavLock) _wavRecorder.Start(filePath, SampleRate, 2); }
    public string? StopWavRecording() { lock (_wavLock) return _wavRecorder.Stop(); }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId)
    {
        AmigaProfile? profile = AmigaProfile.All.FirstOrDefault(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile?.HasRamsey == true && profile.Chipset == AmigaChipset.Aga)
            return [new("kickstart", ["amiga/archive-v39/amiga-os-310-a4000.rom", "amiga/kick40068.A4000", "amiga/amiga-os-310-a4000.rom"])];
        if (profile?.HasRamsey == true)
            return [new("kickstart", ["amiga/archive-v39/amiga-os-310-a3000.rom", "amiga/amiga-os-310-a3000.rom", "amiga/kick40068.A3000", "amiga/kick204.rom"])];
        if (profile?.Chipset == AmigaChipset.Aga)
            return [new("kickstart", ["amiga/kick31.rom", "amiga/kick40068.A1200", "amiga/amiga-os-310-a1200.rom", "amiga/open-firmware/EmuTOS-1.4/contents/emutos-amiga-rom-1.4/emutos-amiga.rom"])];
        return [new("kickstart", ["amiga/kick13.rom", "amiga/kick204.rom"])];
    }
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? LastError { get; private set; }
    public string? MountedDiskPath => DiskPath(0);
    public int ExternalFloppyDriveCount { get { lock (_sync) return _externalFloppyDrives; } }
    public int MaxExternalFloppyDrives => AmigaFloppy.DriveCount - _profile.BuiltInFloppyDrives;
    public int ConnectedFloppyDrives { get { lock (_sync) return ConnectedFloppyDrivesUnsafe(); } }
    public bool SetExternalFloppyDriveCount(int count)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _externalFloppyDrives = Math.Clamp(count, 0, MaxExternalFloppyDrives);
            int connected = ConnectedFloppyDrivesUnsafe();
            _machine.Bus.Floppy.ConnectedDrives = connected;
            bool ok = true;
            for (int drive = connected; drive < Drives; drive++)
            {
                if (_disks[drive].Path is null && !_machine.Bus.Floppy.HasDisk(drive)) continue;
                try { EjectUnsafe(drive); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                { LastError = exception.Message; ok = false; }
            }
            if (ok) LastError = null;
            return ok;
        }
    }
    private int ConnectedFloppyDrivesUnsafe() =>
        Math.Clamp(_profile.BuiltInFloppyDrives + _externalFloppyDrives, 1, AmigaFloppy.DriveCount);
    internal AmigaFloppy Floppy { get { lock (_sync) return _machine.Bus.Floppy; } }
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> uses = [];
                for (int drive = 0; drive < Drives; drive++)
                    if (_disks[drive].Path is { } path) uses.Add(new MediaUse(SlotOf(drive), path, _disks[drive].Writable));
                return uses;
            }
        }
    }
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get
        {
            lock (_sync)
            {
                List<EmulatorDiskDriveStatus> drives = [];
                for (int drive = 0; drive < Drives; drive++)
                    drives.Add(new EmulatorDiskDriveStatus(drive, _disks[drive].Path, _disks[drive].Writable, _machine.Bus.Floppy.IsDirty(drive)));
                return drives;
            }
        }
    }
    public string? DiskPath(int drive) { lock (_sync) return _disks[CheckDrive(drive)].Path; }
    public DriveActivity GetFloppyActivity(int drive)
    {
        lock (_sync)
        {
            AmigaFloppy floppy = _machine.Bus.Floppy;
            if (floppy.ConsumeWriteActivity(drive)) return DriveActivity.Write;
            return floppy.IsMotorOn(drive) ? DriveActivity.Read : DriveActivity.Idle;
        }
    }
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(static register => $"{register.Name}={register.Value:X8}"));

    public string? HdfPath { get { lock (_sync) return _hdfPath; } }
    public bool IsHdfSupported { get { lock (_sync) return _machine.Bus.HardDisk is not null; } }
    public bool IsDefaultHdfAvailable => IsHdfSupported && TryResolveDefaultHdfPath(AmigaConfigurationCatalog.DefaultWorkbenchHdfPath) is not null;
    public bool AttachDefaultHdf()
    {
        lock (_sync)
        {
            if (_machine.Bus.HardDisk is null) { LastError = _localization.GetString("Amiga_HdfRequiresA600"); return false; }
            if (TryResolveDefaultHdfPath(AmigaConfigurationCatalog.DefaultWorkbenchHdfPath) is not { } fullPath) return false;
            return AttachHdfUnsafe(fullPath);
        }
    }
    public bool AttachHdf(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        lock (_sync) return AttachHdfUnsafe(filePath);
    }
    public bool EjectHdf()
    {
        lock (_sync) return EjectHdfUnsafe();
    }
    private bool AttachHdfUnsafe(string filePath)
    {
        if (_machine.Bus.HardDisk is not { } disk) { LastError = _localization.GetString("Amiga_HdfRequiresA600"); return false; }
        try
        {
            string full = Path.GetFullPath(filePath);
            byte[] image = File.ReadAllBytes(full);
            disk.AttachImage(image);
            _hdfPath = full;
            _hdfImage = image;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { LastError = ex.Message; return false; }
    }
    private bool EjectHdfUnsafe()
    {
        try
        {
            if (_hdfPath is not null && _hdfImage is not null && _machine.Bus.HardDisk is { IsDirty: true } disk)
            {
                File.WriteAllBytes(_hdfPath, _hdfImage);
                disk.ClearDirty();
            }
            _machine.Bus.HardDisk?.EjectImage();
            _hdfPath = null;
            _hdfImage = null;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { LastError = ex.Message; return false; }
    }
    private void ApplyDefaultHdfUnsafe()
    {
        if (_profile.DefaultHdfPath is { } relativePath && TryResolveDefaultHdfPath(relativePath) is { } fullPath)
            _ = AttachHdfUnsafe(fullPath);
    }
    internal static string? TryResolveDefaultHdfPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        string full = Path.GetFullPath(relativePath);
        if (File.Exists(full)) return full;
        string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        for (int depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, normalized);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
    public AmigaProfile CurrentProfile => _profile;
    public AmigaTrapdoorModule TrapdoorModule => _trapdoor;
    public AmigaZorroFastRamSize SideFastRam => _sideFastRam;
    public AmigaPcmciaCard PcmciaCard => _pcmciaCard;
    public AmigaParallelDevice ParallelDevice { get { lock (_sync) return _parallelDevice; } }
    public string? PrinterProfileId => _printerHost.Profile?.Id;
    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;
    public bool SetPrinter(string? profileId)
    {
        if (string.IsNullOrEmpty(profileId))
            return _printerHost.SetPrinter(null);
        return _printerHost.SetPrinter(profileId);
    }
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => PrintoutExporter.SavePng(RenderPrintout(), filePath);
    public void ClearPrintout()
    {
        _printerHost.Clear();
        lock (_sync) _machine.Bus.ParallelPort.ClearPrinterOutput();
    }
    public void SetParallelDevice(AmigaParallelDevice device)
    {
        if (device == AmigaParallelDevice.Printer)
        {
            if (_printerHost.Profile is null)
                _printerHost.SetPrinter("fx80");
            return;
        }
        if (_printerHost.Profile is not null)
            _printerHost.SetPrinter(null);
        lock (_sync)
        {
            _parallelDevice = device;
            _machine.Bus.ParallelPort.Device = device;
        }
    }
    private void AttachPrinterFromHost(PrinterProfile? profile, PrintCapture? capture)
    {
        lock (_sync)
        {
            _machine.Bus.SetPrinterCapture(capture);
            if (profile is not null)
            {
                _parallelDevice = AmigaParallelDevice.Printer;
                _machine.Bus.ParallelPort.Device = AmigaParallelDevice.Printer;
            }
            else if (_parallelDevice == AmigaParallelDevice.Printer)
            {
                _parallelDevice = AmigaParallelDevice.None;
                _machine.Bus.ParallelPort.Device = AmigaParallelDevice.None;
            }
        }
    }
    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
    public string PrinterOutput { get { lock (_sync) return _machine.Bus.ParallelPort.PrinterOutput; } }
    public int PrinterByteCount { get { lock (_sync) return _machine.Bus.ParallelPort.PrinterByteCount; } }
    public void ClearPrinterOutput() { lock (_sync) _machine.Bus.ParallelPort.ClearPrinterOutput(); }
    public AmigaVideoOutputMode VideoOutputMode { get { lock (_sync) return _videoOutputMode; } }
    public void SetVideoOutputMode(AmigaVideoOutputMode mode)
    {
        lock (_sync)
        {
            _videoOutputMode = mode;
            _machine.VideoOutputMode = mode;
            _frameVersion++;
            PublishFrontFrameUnsafe();
        }
    }
    public bool IsPcmciaSupported => _profile.HasPcmcia;
    public bool IsSideFastRamSupported => !_profile.HasPcmcia;
    public bool IsPcmciaDisabledByFastRam { get { lock (_sync) return _machine.Bus.Pcmcia?.IsSuppressedByFastRam ?? false; } }
    public int PcmciaRamKiB { get { lock (_sync) return _machine.Bus.Pcmcia is { IsCardActive: true } p ? p.SramBytes / 1024 : 0; } }
    public int ChipRamKiB { get { lock (_sync) return _machine.Bus.ChipRam.Length / 1024; } }
    public int SlowRamKiB { get { lock (_sync) return _machine.Bus.SlowRam.Length / 1024; } }
    public int FastRamKiB { get { lock (_sync) return (_machine.Bus.FastRam.Length + _machine.Bus.FastRam32.Length) / 1024; } }
    public bool SetMemoryConfiguration(AmigaTrapdoorModule trapdoor, AmigaZorroFastRamSize fastRam, AmigaPcmciaCard pcmciaCard = AmigaPcmciaCard.None)
    {
        lock (_sync)
        {
            if (trapdoor is AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc)
                fastRam = AmigaZorroFastRamSize.None;
            if (!_profile.IsTrapdoorModuleAllowed(trapdoor)) return false;
            if (fastRam is not (AmigaZorroFastRamSize.None or AmigaZorroFastRamSize.Fast2M or AmigaZorroFastRamSize.Fast4M or AmigaZorroFastRamSize.Fast8M))
                return false;
            if (!_profile.IsPcmciaCardAllowed(pcmciaCard)) return false;
            if (_trapdoor == trapdoor && _sideFastRam == fastRam && _pcmciaCard == pcmciaCard) return true;
            _trapdoor = trapdoor;
            _sideFastRam = fastRam;
            _pcmciaCard = pcmciaCard;
            Rebuild();
            return true;
        }
    }
    public bool SelectProfile(string profileId)
    {
        AmigaProfile? profile = AmigaProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync)
        {
            if (!profile.HasHdd) _ = EjectHdfUnsafe();
            _profile = profile;
            if (!_profile.IsTrapdoorModuleAllowed(_trapdoor)) _trapdoor = AmigaTrapdoorModule.None;
            if (!_profile.IsPcmciaCardAllowed(_pcmciaCard)) _pcmciaCard = AmigaPcmciaCard.None;
            if (_profile.HasPcmcia && _trapdoor is AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc)
                _sideFastRam = AmigaZorroFastRamSize.None;
            int maxExternal = MaxExternalFloppyDrives;
            if (_externalFloppyDrives > maxExternal) _externalFloppyDrives = maxExternal;
            Rebuild();
            ApplyDefaultHdfUnsafe();
        }
        return true;
    }
    public MachineConfiguration ExportConfiguration()
    {
        lock (_sync)
        {
            string? defaultHdfPath = _hdfPath is not null
                && _hdfPath.Replace('\\', '/').EndsWith(AmigaConfigurationCatalog.DefaultWorkbenchHdfPath, StringComparison.OrdinalIgnoreCase)
                ? AmigaConfigurationCatalog.DefaultWorkbenchHdfPath
                : _profile.DefaultHdfPath;
            return AmigaConfigurationCatalog.BuildConfiguration(
                _profile,
                new AmigaMemoryConfiguration(_trapdoor, _sideFastRam, _pcmciaCard),
                _externalFloppyDrives,
                _parallelDevice,
                _videoOutputMode,
                defaultHdfPath,
                printerProfileId: _printerHost.Profile?.Id);
        }
    }
    public bool ApplyConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.Components.Count != 0
            || !new ConfigurationValidator(AmigaConfigurationCatalog.Catalog).Validate(configuration).IsValid)
            return false;

        AmigaResolvedSettings settings = AmigaConfigurationCatalog.ToAmigaSettings(configuration);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            bool profileChanged = !string.Equals(_profile.Id, settings.Profile.Id, StringComparison.OrdinalIgnoreCase);
            if (!settings.Profile.HasHdd) _ = EjectHdfUnsafe();

            _profile = settings.Profile;
            _trapdoor = settings.Memory.Trapdoor;
            _sideFastRam = settings.Memory.SideFastRam;
            _pcmciaCard = settings.Memory.PcmciaCard;
            _parallelDevice = settings.ParallelDevice;
            _videoOutputMode = settings.VideoOutputMode;
            _externalFloppyDrives = Math.Clamp(settings.ExternalFloppyDrives, 0, MaxExternalFloppyDrives);

            if (settings.PrinterProfileId is { } printerId)
                _printerHost.SetPrinter(printerId);
            else if (_printerHost.Profile is not null)
                _printerHost.SetPrinter(null);
            _parallelDevice = settings.ParallelDevice;

            int connected = ConnectedFloppyDrivesUnsafe();
            for (int drive = connected; drive < Drives; drive++)
            {
                if (_disks[drive].Path is null && !_machine.Bus.Floppy.HasDisk(drive)) continue;
                try { EjectUnsafe(drive); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                { LastError = exception.Message; }
            }

            Rebuild();

            if (settings.DefaultHdfPath is { } hdfRel && settings.Profile.HasHdd)
            {
                if (TryResolveDefaultHdfPath(hdfRel) is { } fullPath)
                    _ = AttachHdfUnsafe(fullPath);
            }
            else if (profileChanged && configuration.Parameter(AmigaConfigurationCatalog.DefaultHdfParam) is null)
            {
                ApplyDefaultHdfUnsafe();
            }
        }
        return true;
    }
    public void PowerCycle() { lock (_sync) Rebuild(); }
    public void Reset() { lock (_sync) { _machine.Reset(); _queuedMouseX = _queuedMouseY = 0; TotalCycles = 0; BreakpointHit = false; _frameVersion++; PublishFrontFrameUnsafe(); } }
    public bool StepFrame()
    {
        Func<int, AmigaJoystickInput>? perPort = HostGamepadForPort;
        AmigaJoystickInput pad1 = perPort is not null ? perPort(1) : default;
        AmigaJoystickInput pad2 = perPort is not null ? perPort(2) : default;
        lock (_sync)
        {
            ServeSerialUnsafe();
            if (!_hasRom) return false;
            _gamepadJoystick[0] = pad1;
            _gamepadJoystick[1] = pad2;
            ApplyJoystickUnsafe(1);
            ApplyJoystickUnsafe(2);
            ApplyQueuedMouseMotionUnsafe();
            BreakpointHit = false;
            long cycles = 0;
            AmigaMachineClock clock = _machine.Clock;
            long startFrame = clock.TotalFrames;
            int multiplier = _profile.ClockMultiplier;
            long maxCycles = (long)AmigaProfile.LinesPerLongFrame * AmigaProfile.CpuCyclesPerLine * multiplier + 4096;
            while (clock.TotalFrames == startFrame && cycles < maxCycles)
            {
                long step;
                if (_breakpoints.Count == 0)
                {
                    int frameLines = (_machine.Bus.Custom.Denise.Bplcon0 & 0x0004) != 0 && clock.LongFrame
                        ? AmigaProfile.LinesPerLongFrame
                        : AmigaProfile.LinesPerFrame;
                    long remainingChip = (long)frameLines * AmigaProfile.CpuCyclesPerLine
                        - ((long)clock.Line * AmigaProfile.CpuCyclesPerLine + clock.LineCycleRemainder);
                    long budget = remainingChip > 0 ? remainingChip * multiplier - clock.ChipCycleRemainder : multiplier;
                    if (budget <= 0) budget = 1;
                    step = _machine.Machine.Run(budget, CancellationToken.None).CyclesExecuted;
                }
                else
                {
                    step = _machine.Machine.RunInstruction();
                }
                if (step <= 0) break;
                cycles += step;
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles;
            _frameVersion++;
            PublishFrontFrameUnsafe();
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { ServeSerialUnsafe(); if (!_hasRom) return; TotalCycles += _machine.Machine.RunInstruction(); _frameVersion++; PublishFrontFrameUnsafe(); } }
    private void PublishFrontFrameUnsafe()
    {
        _guestPointerDrawn = _machine.Bus.Custom.Denise.SpriteDrawn(0);
        lock (_frameLock)
        {
            _machine.CopyFrameTo(_frontBuffer);
            _publishedFrameVersion = _frameVersion;
        }
    }
    /// <summary>Presses and releases the keys for a text; refused whole when a character has no key or it does not fit.</summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            AmigaKeyboard keyboard = _machine.Bus.Keyboard;
            int codes = 0;
            foreach (char character in text)
            {
                if (!AmigaKeyMap.TryGetCharacter(character, out _, out bool shift)) return false;
                codes += shift ? 4 : 2;
            }

            if (!_hasRom || codes > AmigaKeyboard.Capacity - keyboard.Waiting) return false;
            foreach (char character in text)
            {
                _ = AmigaKeyMap.TryGetCharacter(character, out byte code, out bool shift);
                if (shift) keyboard.SetKey(AmigaKeyMap.LeftShift, true);
                keyboard.SetKey(code, true);
                keyboard.SetKey(code, false);
                if (shift) keyboard.SetKey(AmigaKeyMap.LeftShift, false);
            }

            return true;
        }
    }
    public void SetKey(byte code, bool down) { lock (_sync) _machine.Bus.Keyboard.SetKey(code, down); }
    public void ReleaseKeys() { lock (_sync) _machine.Bus.Keyboard.ReleaseAll(); }
    /// <summary>The guest pointer is sprite 0 (Workbench): once it has been drawn, the host pointer is hidden over the screen.</summary>
    public bool GuestPointerDrawn => _guestPointerDrawn;

    /// <summary>Captures all disk/HDF UI status under a single <c>_sync</c> acquisition.</summary>
    public AmigaUiStatusSnapshot GetUiStatusSnapshot()
    {
        lock (_sync)
        {
            AmigaFloppy floppy = _machine.Bus.Floppy;
            var slots = new AmigaUiDiskSlot[Drives];
            for (int drive = 0; drive < Drives; drive++)
            {
                DriveActivity activity = floppy.ConsumeWriteActivity(drive)
                    ? DriveActivity.Write
                    : floppy.IsMotorOn(drive) ? DriveActivity.Read : DriveActivity.Idle;
                slots[drive] = new AmigaUiDiskSlot(_disks[drive].Path, _disks[drive].Writable, floppy.IsDirty(drive), activity);
            }
            bool hdfSupported = _machine.Bus.HardDisk is not null;
            return new AmigaUiStatusSnapshot(
                _externalFloppyDrives,
                ConnectedFloppyDrivesUnsafe(),
                slots,
                hdfSupported,
                _hdfPath,
                hdfSupported && TryResolveDefaultHdfPath(AmigaConfigurationCatalog.DefaultWorkbenchHdfPath) is not null,
                LastError);
        }
    }

    public bool SetMouse(int deltaX, int deltaY, bool leftButton, bool rightButton = false)
    {
        lock (_sync)
        {
            _queuedMouseX += deltaX;
            _queuedMouseY += deltaY;
            _machine.Bus.SetMouseButtons(leftButton, rightButton);
            return _hasRom;
        }
    }
    /// <summary>
    /// Brings the guest pointer (sprite 0) under a pixel of the 640x512 picture with relative motion, as the Atari ST does on entry:
    /// the motion still needed is the target minus where the pointer is drawn. It replaces any motion still queued, since that is
    /// not drawn yet. Does nothing until the guest has drawn its pointer. ponytail: assumes 1 count = 1 frame dot, as measured in HiRes Workbench 1.3.
    /// </summary>
    public void PointMouseAt(double pictureX, double pictureY)
    {
        lock (_sync)
        {
            if (!_machine.Bus.Custom.Denise.TryGetPointerPosition(out int x, out int y)) return;
            _queuedMouseX = (long)Math.Round(pictureX) - x;
            _queuedMouseY = (long)Math.Round(pictureY) - y;
        }
    }

    private void ApplyQueuedMouseMotionUnsafe()
    {
        int dx = (int)Math.Clamp(_queuedMouseX, -127, 127);
        int dy = (int)Math.Clamp(_queuedMouseY, -127, 127);
        _queuedMouseX -= dx;
        _queuedMouseY -= dy;
        _machine.Bus.Custom.MoveMouse(dx, dy);
    }
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is < 1 or > 2) return false;
        lock (_sync)
        {
            _remoteJoystick[port - 1] = new(up, down, left, right, fire, false);
            ApplyJoystickUnsafe(port);
        }
        return true;
    }

    private void ApplyJoystickUnsafe(int port)
    {
        AmigaJoystickInput remote = _remoteJoystick[port - 1];
        AmigaJoystickInput pad = _gamepadJoystick[port - 1];
        _machine.Bus.SetJoystick(
            port,
            remote.Up || pad.Up,
            remote.Down || pad.Down,
            remote.Left || pad.Left,
            remote.Right || pad.Right,
            remote.Fire || pad.Fire,
            remote.Fire2 || pad.Fire2);
    }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Amiga frame must be 640x512.", nameof(bgra));
        lock (_frameLock)
        {
            if (lastVersion == _publishedFrameVersion) return false;
            _frontBuffer.CopyTo(bgra);
            lastVersion = _publishedFrameVersion;
            return true;
        }
    }
    public byte[] SaveState()
    {
        lock (_sync)
            return JsonSerializer.SerializeToUtf8Bytes(new AmigaSaveState(
                SaveStateVersion,
                _profile.Id,
                TotalCycles,
                _machine.Capture(),
                DiskState(0),
                DiskState(1),
                _queuedMouseX,
                _queuedMouseY,
                _trapdoor,
                _sideFastRam,
                _pcmciaCard,
                DiskState(2),
                DiskState(3),
                _externalFloppyDrives));
    }

    /// <summary>
    /// Replaces the machine and its disks with the state's. Nothing changes unless the whole load succeeds: the state's files
    /// are claimed first (the machine's own disks are set aside, so a disk moving between drives is no conflict), the disks
    /// being replaced are written back, the state's disks are judged against the files as they are then, and only then the
    /// machine and the disks are swapped in together.
    /// </summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException(_localization.GetString(ErrorStateTooLargeKey));
        AmigaSaveState? state;
        try { state = JsonSerializer.Deserialize<AmigaSaveState>(data); }
        catch (JsonException) { throw new InvalidDataException(_localization.GetString(ErrorNotStateKey)); }
        AmigaProfile? profile = state is null ? null : AmigaProfile.All.FirstOrDefault(item => item.Id == state.ProfileId);
        if (state is not { Version: SaveStateVersion, Machine: not null } || profile is null || state.TotalCycles < 0
            || !ValidDisk(state.Df0) || !ValidDisk(state.Df1) || !ValidDisk(state.Df2) || !ValidDisk(state.Df3))
            throw new InvalidDataException(_localization.GetString(ErrorNotStateKey));
        AmigaDiskSave?[] disks = [state.Df0, state.Df1, state.Df2, state.Df3];
        for (int i = 0; i < Drives; i++)
            for (int j = i + 1; j < Drives; j++)
                if (disks[i] is { } first && disks[j] is { } second && SamePath(first.Path, second.Path) && (first.Writable || second.Writable))
                    throw new InvalidDataException(_localization.GetString(ErrorNotStateKey)); // one writable file in two drives
        bool[] writable = new bool[Drives];
        for (int drive = 0; drive < Drives; drive++)
        {
            if (disks[drive] is not { } disk) continue;
            writable[drive] = WritableNow(disk);
            // Unsaved writes that could not be written back would be lost in the machine: refuse the state instead.
            if (disk.Dirty && !writable[drive]) throw new InvalidDataException(_localization.Format(ErrorStateReadOnlyKey, Path.GetFileName(disk.Path)));
        }

        byte[] rom = LoadRom(out bool hasRom);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            DiskSlot[] replaced = _disks;
            bool[] changed = new bool[Drives];
            for (int drive = 0; drive < Drives; drive++)
                changed[drive] = !SameMedium(replaced[drive], _machine.Bus.Floppy.RawImage(drive), disks[drive]);

            _disks = [new DiskSlot(), new DiskSlot(), new DiskSlot(), new DiskSlot()];
            bool committed = false;
            try
            {
                for (int drive = 0; drive < Drives; drive++)
                    if (disks[drive] is { } disk) ClaimStateDisk(drive, disk, writable[drive]);
                // A drive that already holds this very image (same file, same bytes, writable on both sides) keeps its slot and
                // its unsaved flag: nothing is written back, so repeated loads cannot write the same image to a new conflict file.
                bool[] keep = new bool[Drives];
                bool[] heldDirty = new bool[Drives];
                for (int drive = 0; drive < Drives; drive++)
                {
                    keep[drive] = disks[drive] is not null && !changed[drive] && writable[drive] && replaced[drive].Writable;
                    heldDirty[drive] = _machine.Bus.Floppy.IsDirty(drive);
                }
                for (int drive = 0; drive < Drives; drive++)
                    if (!keep[drive]) WriteBack(replaced[drive], _machine.Bus.Floppy, drive);

                // Judged now, after the write-back: the file is then what the replaced disks left in it.
                DiskSlot[] next = new DiskSlot[Drives];
                bool[] dirty = new bool[Drives];
                for (int drive = 0; drive < Drives; drive++)
                {
                    if (disks[drive] is not { } disk) { next[drive] = new DiskSlot(); continue; }
                    next[drive] = keep[drive] ? replaced[drive] : SlotFromState(disk, writable[drive], replaced);
                    // Unsaved writes of the held disk stay unsaved; a file that differs from the saved image gets the image written on eject.
                    dirty[drive] = writable[drive] && ((keep[drive] && heldDirty[drive]) || disk.Dirty || FileDiffers(next[drive].Path!, disk.Contents));
                }

                AmigaTrapdoorModule trapdoor = state.Trapdoor is { } savedTrapdoor && profile.IsTrapdoorModuleAllowed(savedTrapdoor)
                    ? savedTrapdoor
                    : AmigaTrapdoorModule.None;
                AmigaZorroFastRamSize sideFastRam = state.SideFastRam is { } savedFastRam
                    && savedFastRam is (AmigaZorroFastRamSize.None or AmigaZorroFastRamSize.Fast2M or AmigaZorroFastRamSize.Fast4M or AmigaZorroFastRamSize.Fast8M)
                    ? savedFastRam
                    : AmigaZorroFastRamSize.None;
                if (trapdoor is AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc)
                    sideFastRam = AmigaZorroFastRamSize.None;
                AmigaPcmciaCard pcmciaCard = state.PcmciaCard is { } savedPcmcia && profile.IsPcmciaCardAllowed(savedPcmcia)
                    ? savedPcmcia
                    : AmigaPcmciaCard.None;
                AmigaMemoryConfiguration? memory = trapdoor == AmigaTrapdoorModule.None
                    && sideFastRam == AmigaZorroFastRamSize.None
                    && pcmciaCard == AmigaPcmciaCard.None
                    ? null
                    : new AmigaMemoryConfiguration(trapdoor, sideFastRam, pcmciaCard);
                AmigaMachine machine = AmigaMachine.Create(profile, rom, memory, LoadA2091Rom(profile));
                machine.Bus.ParallelPort.Device = _parallelDevice;
                machine.Bus.SetPrinterCapture(_printerHost.Capture);
                machine.VideoOutputMode = _videoOutputMode;
                int highestSavedDrive = -1;
                for (int drive = 0; drive < Drives; drive++)
                    if (disks[drive] is not null) highestSavedDrive = drive;
                int requiredExternal = highestSavedDrive >= profile.BuiltInFloppyDrives
                    ? highestSavedDrive - profile.BuiltInFloppyDrives + 1
                    : 0;
                int externalFloppyDrives = Math.Clamp(Math.Max(state.ExternalFloppyDrives, requiredExternal), 0, AmigaFloppy.DriveCount - profile.BuiltInFloppyDrives);
                machine.Bus.Floppy.ConnectedDrives = Math.Clamp(profile.BuiltInFloppyDrives + externalFloppyDrives, 1, Drives);
                // The disks go in before Restore: a write in progress is bound to the track of the disk in the drive when it is restored.
                for (int drive = 0; drive < Drives; drive++)
                    if (disks[drive] is { } disk) machine.Bus.Floppy.InsertImage(drive, disk.Contents, !writable[drive], dirty[drive]);
                machine.Restore(state.Machine);
                for (int drive = 0; drive < Drives; drive++)
                    if (changed[drive]) machine.Bus.Floppy.MarkChanged(drive); // the guest sees a disk change

                machine.Bus.Custom.Paula.DynamicRateControlEnabled = true;
                _profile = profile; _rom = rom; _hasRom = hasRom; Volatile.Write(ref _machine, machine); _disks = next;
                _externalFloppyDrives = externalFloppyDrives;
                _trapdoor = trapdoor; _sideFastRam = sideFastRam; _pcmciaCard = pcmciaCard;
                _queuedMouseX = state.QueuedMouseX; _queuedMouseY = state.QueuedMouseY;
                TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++;
                PublishFrontFrameUnsafe();
                committed = true;
            }
            finally
            {
                if (!committed) _disks = replaced;
            }
        }
    }
    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            int pcBits = _profile.CpuModel >= M68kCpuModel.Mc68ec030 ? 32 : 24;
            List<CpuRegisterSnapshot> result = [new("PC", (uint)cpu.GetRegister("PC"), pcBits), new("SR", (uint)cpu.GetRegister("SR"), 16)];
            for (int i = 0; i < 8; i++) { result.Add(new($"D{i}", (uint)cpu.GetRegister($"D{i}"), 32)); result.Add(new($"A{i}", (uint)cpu.GetRegister($"A{i}"), 32)); }
            if (_profile.CpuModel >= M68kCpuModel.Mc68ec020)
            {
                result.Add(new("VBR", (uint)cpu.GetRegister("VBR"), 32));
                result.Add(new("CACR", (uint)cpu.GetRegister("CACR"), 32));
            }
            if (_profile.CpuModel == M68kCpuModel.Mc68030)
            {
                result.Add(new("TC", (uint)cpu.GetRegister("TC"), 32));
                result.Add(new("TT0", (uint)cpu.GetRegister("TT0"), 32));
                result.Add(new("TT1", (uint)cpu.GetRegister("TT1"), 32));
                result.Add(new("MMUSR", (uint)cpu.GetRegister("MMUSR"), 16));
            }
            return result;
        }
    }
    public byte[] ReadMemory(uint address, int length)
    { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i=0;i<length;i++) result[i]=_machine.Bus.PeekByte(address + (uint)i); return result; } }
    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            uint mask = _profile.CpuModel >= M68kCpuModel.Mc68ec030 ? 0xFFFF_FFFFu : 0x00FF_FFFFu;
            return Disassembler68000.Disassemble(address, instructionCount, _machine.Bus.PeekByte, _machine.Machine.Cpu.ProgramCounter, _breakpoints, mask);
        }
    }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    /// <summary>
    /// Puts an ADF in DF0 (0) or DF1 (1). The new file is claimed and read first; the old disk's unsaved writes are written
    /// back before the new one replaces it, and a failed write leaves the old disk in.
    /// </summary>
    public bool InsertDisk(string path, int drive)
    {
        if (string.IsNullOrWhiteSpace(path) || (uint)drive >= Drives) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (drive >= ConnectedFloppyDrivesUnsafe())
            {
                LastError = $"DF{drive}: is not connected.";
                return false;
            }
            try
            {
                string full = Path.GetFullPath(path);
                FileInfo info = new(full);
                string ext = info.Extension;
                bool isAdf = string.Equals(ext, ".adf", StringComparison.OrdinalIgnoreCase);
                bool isDms = string.Equals(ext, ".dms", StringComparison.OrdinalIgnoreCase);
                bool isScp = string.Equals(ext, ".scp", StringComparison.OrdinalIgnoreCase);
                if (!isAdf && !isDms && !isScp) { LastError = _localization.GetString(ErrorNotAdfKey); return false; }

                byte[] imageBytes;
                bool isExtended = false;
                bool writable;
                if (isAdf)
                {
                    if (info.Length is < 8 or > MaxStateBytes) { LastError = _localization.Format(ErrorAdfSizeKey, AmigaFloppy.ImageBytes); return false; }
                    imageBytes = File.ReadAllBytes(full);
                    isExtended = AmigaFloppy.IsExtendedAdf(imageBytes);
                    if (!isExtended && imageBytes.Length != AmigaFloppy.ImageBytes) { LastError = _localization.Format(ErrorAdfSizeKey, AmigaFloppy.ImageBytes); return false; }
                    if (isExtended && !IsValidExtendedAdf(imageBytes)) { LastError = _localization.GetString(ErrorNotAdfKey); return false; }
                    writable = !isExtended && !info.IsReadOnly;
                }
                else if (isScp)
                {
                    if (info.Length is < AmigaScpDecoder.FileHeaderBytes or > MaxStateBytes) { LastError = _localization.GetString(ErrorNotAdfKey); return false; }
                    byte[] rawScp = File.ReadAllBytes(full);
                    imageBytes = AmigaScpDecoder.DecodeToExtendedAdf(rawScp);
                    isExtended = true;
                    writable = false;
                }
                else
                {
                    if (info.Length is < AmigaDmsDecoder.FileHeaderBytes or > MaxStateBytes) { LastError = _localization.GetString(ErrorNotAdfKey); return false; }
                    byte[] rawDms = File.ReadAllBytes(full);
                    imageBytes = AmigaDmsDecoder.DecodeToAdf(rawDms);
                    writable = false;
                }

                MediaLocks.Claim(this, SlotOf(drive), full, writable);
                AmigaFloppy floppy = _machine.Bus.Floppy;
                MediaFileVersion version = MediaFileVersion.Of(full);
                bool sameFile = _disks[drive].Path is { } current && SamePath(current, full);
                WriteBack(_disks[drive], floppy, drive);
                if (sameFile && writable)
                {
                    // The old disk was this file: its unsaved writes are in it now, so read it again.
                    imageBytes = File.ReadAllBytes(full);
                    version = MediaFileVersion.Of(full);
                }

                if (isExtended) floppy.InsertExtendedAdf(drive, imageBytes, writeProtected: true);
                else floppy.Insert(drive, imageBytes, !writable);
                _disks[drive] = new DiskSlot { Path = full, Writable = writable, Version = version, InsertId = Guid.NewGuid() };
                LastError = null; return true;
            }
            catch (MediaInUseException)
            { LastError = MediaInUseException.MessageKey; return false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
            { LastError = exception.Message; return false; }
        }
    }

    /// <summary>Takes the disk out of a drive, writing its unsaved changes to the file first. A failed write keeps the disk in.</summary>
    public bool EjectDisk(int drive)
    {
        if ((uint)drive >= Drives) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (drive >= ConnectedFloppyDrivesUnsafe())
            {
                LastError = $"DF{drive}: is not connected.";
                return false;
            }
            try { EjectUnsafe(drive); LastError = null; return true; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; }
        }
    }

    /// <summary>Writes the whole ADF of a drive back to its file if it has unsaved writes; the disk stays in the drive.</summary>
    public bool SaveDisk(int driveIndex = 0)
    {
        if ((uint)driveIndex >= Drives) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disks[driveIndex].Path is null) { LastError = _localization.GetString(ErrorNoDiskKey); return false; }
            try { WriteBack(_disks[driveIndex], _machine.Bus.Floppy, driveIndex); LastError = null; return true; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; }
        }
    }

    /// <summary>Closing writes each drive's unsaved changes. A drive whose file refuses them gets a conflict file; a drive that still fails is logged and the other drive is still written.</summary>
    public void Dispose()
    {
        _printerHost.Changed -= OnPrinterHostChanged;
        _printerHost.Dispose();
        SerialSocket.Serve((ISerialMachinePort?)null);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                for (int drive = 0; drive < Drives; drive++) CloseDrive(drive);
            }
            finally { MediaLocks.Unregister(this); }
        }
    }

    private void ServeSerialUnsafe()
    {
        if (SerialSocket.Link?.AttachedId is null)
        {
            SerialSocket.Serve((ISerialMachinePort?)null);
            return;
        }

        SerialSocket.Serve(_machine.Bus.Custom.PaulaSerial);
    }

    private void Rebuild()
    {
        byte[] rom = LoadRom(out bool hasRom);
        AmigaMemoryConfiguration? memory = _trapdoor == AmigaTrapdoorModule.None
            && _sideFastRam == AmigaZorroFastRamSize.None
            && _pcmciaCard == AmigaPcmciaCard.None
            ? null
            : new AmigaMemoryConfiguration(_trapdoor, _sideFastRam, _pcmciaCard);
        AmigaMachine machine = AmigaMachine.Create(_profile, rom, memory, LoadA2091Rom(_profile));
        machine.Bus.Custom.Paula.DynamicRateControlEnabled = true;
        machine.Bus.ParallelPort.Device = _parallelDevice;
        machine.Bus.SetPrinterCapture(_printerHost.Capture);
        machine.VideoOutputMode = _videoOutputMode;
        machine.Bus.Floppy.ConnectedDrives = ConnectedFloppyDrivesUnsafe();
        if (_hdfImage is not null && machine.Bus.HardDisk is { } hdd)
            hdd.AttachImage(_hdfImage);
        AmigaFloppy from = _machine.Bus.Floppy, to = machine.Bus.Floppy;
        for (int drive = 0; drive < Drives; drive++)
            if (_disks[drive].Path is not null && from.RawImage(drive) is { } raw)
                to.InsertImage(drive, raw, !_disks[drive].Writable, from.IsDirty(drive));
        _rom = rom; _hasRom = hasRom; Volatile.Write(ref _machine, machine); _queuedMouseX = _queuedMouseY = 0; TotalCycles = 0; BreakpointHit = false; _frameVersion++;
        PublishFrontFrameUnsafe();
    }

    private void ClaimStateDisk(int drive, AmigaDiskSave disk, bool writable)
    {
        try { MediaLocks.Claim(this, SlotOf(drive), Path.GetFullPath(disk.Path), writable); }
        catch (MediaInUseException) { throw new InvalidDataException(_localization.Format(MediaInUseException.MessageKey, Path.GetFileName(disk.Path))); }
    }

    // The unsaved writes of a drive go to its file. A file changed outside is not overwritten: the drive writes a new file
    // beside it (MediaFileVersion) and keeps using that path. Nothing is written for a clean or read-only disk.
    private static void WriteBack(DiskSlot slot, AmigaFloppy floppy, int drive)
    {
        if (slot.Path is null || !slot.Writable || !floppy.IsDirty(drive)) return;
        MediaFileVersion version = slot.Version ?? MediaFileVersion.Unseen();
        string target = version.PathToWrite(slot.Path);
        File.WriteAllBytes(target, floppy.Image(drive)!);
        version.Wrote(slot.Path, target);
        slot.Version = version;
        slot.Path = target;
        floppy.ClearDirty(drive);
    }

    private void EjectUnsafe(int drive)
    {
        WriteBack(_disks[drive], _machine.Bus.Floppy, drive);
        if (_machine.Bus.Floppy.HasDisk(drive)) _machine.Bus.Floppy.Eject(drive);
        _disks[drive] = new DiskSlot();
    }

    private void CloseDrive(int drive)
    {
        DiskSlot slot = _disks[drive];
        AmigaFloppy floppy = _machine.Bus.Floppy;
        try { WriteBack(slot, floppy, drive); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            string path = slot.Path!;
            try
            {
                // The file refused the writes: they go to a conflict file beside it, and the user is told as for any conflict.
                string target = MediaFileVersion.Unseen().PathToWrite(path);
                File.WriteAllBytes(target, floppy.Image(drive)!);
                slot.Version?.Wrote(path, target);
                slot.Path = target;
                floppy.ClearDirty(drive);
                LogCloseWrittenBeside(path, target);
            }
            catch (Exception fallback) when (fallback is IOException or UnauthorizedAccessException)
            {
                LogCloseWriteFailed(fallback, path);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Amiga disk {Path} refused its unsaved writes when the emulator closed; they were written to {ConflictPath}.")]
    private partial void LogCloseWrittenBeside(string path, string conflictPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "Amiga disk {Path} refused its unsaved writes when the emulator closed, and no conflict file could be written.")]
    private partial void LogCloseWriteFailed(Exception exception, string path);

    private AmigaDiskSave? DiskState(int drive)
    {
        DiskSlot slot = _disks[drive];
        if (slot.Path is null) return null;
        // The hash is kept only while this drive may still write the file: a file changed outside is not vouched for.
        byte[]? hash = MayWrite(slot) ? HashOf(slot.Path) : null;
        return new AmigaDiskSave(slot.Path, slot.Writable, _machine.Bus.Floppy.IsDirty(drive), _machine.Bus.Floppy.RawImage(drive)!, hash, slot.InsertId);
    }

    // A drive may write its file only if the file is still the one its version describes: the path comes back unchanged.
    private static bool MayWrite(DiskSlot slot) =>
        slot.Writable && slot.Path is { } path && slot.Version is { } version && string.Equals(version.PathToWrite(path), path, StringComparison.Ordinal);

    // A state's file is trusted when it is still the saved one: the saved hash or the saved bytes, or the very insertion the
    // state saved (same insert id, same path, still writable). Trusted files are tracked; any other file is Unseen, so its
    // writes go beside it. A file that is missing now is written again at its path.
    private static DiskSlot SlotFromState(AmigaDiskSave disk, bool writable, DiskSlot[] replaced)
    {
        string full = Path.GetFullPath(disk.Path);
        bool trusted = writable && File.Exists(full) && (MatchesSavedHash(full, disk.FileHash) || MatchesSavedBytes(full, disk.Contents)
            || replaced.Any(slot => SameInsertion(slot, disk.InsertId, full)));
        return new DiskSlot
        {
            Path = full,
            Writable = writable,
            Version = trusted ? MediaFileVersion.Of(full) : MediaFileVersion.Unseen(),
            InsertId = disk.InsertId ?? Guid.NewGuid(),
        };
    }

    private static bool SameInsertion(DiskSlot slot, Guid? insertId, string full) =>
        insertId is { } id && slot.InsertId == id && slot.Writable && slot.Path is { } path && SamePath(path, full) && MayWrite(slot);

    private static bool MatchesSavedHash(string full, byte[]? saved) =>
        saved is not null && HashOf(full) is { } now && now.AsSpan().SequenceEqual(saved);

    private static bool MatchesSavedBytes(string full, byte[] contents) =>
        ReadOrNull(full) is { } bytes && bytes.AsSpan().SequenceEqual(contents);

    private static bool FileDiffers(string full, byte[] contents) => File.Exists(full) && !MatchesSavedBytes(full, contents);

    // A state's file is used only when it is an ADF (standard or extended) or decoded DMS, and its writes only while it is writable now.
    private static bool ValidDisk(AmigaDiskSave? disk)
    {
        if (disk is null) return true;
        if (disk.Contents is null || string.IsNullOrWhiteSpace(disk.Path) || !Path.IsPathFullyQualified(disk.Path)) return false;
        string ext = Path.GetExtension(disk.Path);
        if (string.Equals(ext, ".dms", StringComparison.OrdinalIgnoreCase))
            return disk.Contents.Length == AmigaFloppy.ImageBytes && !disk.Writable && !disk.Dirty;
        if (string.Equals(ext, ".scp", StringComparison.OrdinalIgnoreCase))
            return !disk.Writable && !disk.Dirty && IsValidExtendedAdf(disk.Contents);
        if (!string.Equals(ext, ".adf", StringComparison.OrdinalIgnoreCase)) return false;
        if (AmigaFloppy.IsExtendedAdf(disk.Contents))
            return !disk.Writable && !disk.Dirty && IsValidExtendedAdf(disk.Contents);
        return disk.Contents.Length == AmigaFloppy.ImageBytes
            && (!File.Exists(disk.Path) || new FileInfo(disk.Path).Length == AmigaFloppy.ImageBytes);
    }

    private static bool IsValidExtendedAdf(byte[] data)
    {
        try
        {
            new AmigaFloppy().InsertExtendedAdf(0, data, writeProtected: true);
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private static bool WritableNow(AmigaDiskSave disk) =>
        disk.Writable
        && string.Equals(Path.GetExtension(disk.Path), ".adf", StringComparison.OrdinalIgnoreCase)
        && !AmigaFloppy.IsExtendedAdf(disk.Contents)
        && !(File.Exists(disk.Path) && new FileInfo(disk.Path).IsReadOnly);

    // The same medium: the same file and the same bytes. Anything else is a disk change the guest must see.
    private static bool SameMedium(DiskSlot current, byte[]? image, AmigaDiskSave? next)
    {
        if (current.Path is null || next is null) return current.Path is null && next is null;
        return image is not null && SamePath(current.Path, next.Path) && image.AsSpan().SequenceEqual(next.Contents);
    }

    private static byte[]? ReadOrNull(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static byte[]? HashOf(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return SHA256.HashData(stream);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static string SlotOf(int drive) => $"df{drive}";

    private static int CheckDrive(int drive) => (uint)drive < Drives ? drive : throw new ArgumentOutOfRangeException(nameof(drive), "Only DF0 through DF3 are fitted.");

    private byte[] LoadRom(out bool available)
    {
        available = false;
        try
        {
            string? path = _useProfileRomLookup ? FindLocalRom(_profile) : _findRom();
            if (path is not null && new FileInfo(path).Length is 262144 or 524288)
            { byte[] image = File.ReadAllBytes(path); available=true; return image; }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new byte[256 * 1024];
    }
    private static string? FindLocalRom(AmigaProfile profile)
    {
        string[] candidates = profile.HasRamsey && profile.Chipset == AmigaChipset.Aga
            ? ["archive-v39/amiga-os-310-a4000.rom", "kick40068.A4000", "amiga-os-310-a4000.rom", "archive-v39/kick40068.A4000"]
            : profile.HasRamsey
            ? ["kick31-a3000.rom", "amiga-os-310-a3000.rom", "archive-v39/amiga-os-310-a3000.rom", "kick40068.A3000", "archive-v39/kick40068.A3000", "archive-v39/amiga-os-204.rom", "kick204.rom"]
            : profile.Chipset == AmigaChipset.Aga
            ? ["kick31.rom", "kick40068.A1200", "amiga-os-310-a1200.rom", "archive-v39/kick40068.A1200", "archive-v39/amiga-os-310-a1200.rom", "open-firmware/EmuTOS-1.4/contents/emutos-amiga-rom-1.4/emutos-amiga.rom"]
            : profile.HasIde
                ? ["archive-v39/kick37350.A600", "archive-v39/amiga-os-205.rom", "kick205.rom", "archive-v39/amiga-os-204.rom", "kick204.rom", "kick13.rom"]
                : profile.Chipset == AmigaChipset.Ecs
                    ? ["archive-v39/amiga-os-204.rom", "kick204.rom", "kick13.rom"]
                    : ["kick13.rom", "archive-v39/amiga-os-204.rom", "kick204.rom"];
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            foreach (string file in candidates)
            {
                string path = Path.Combine(directory.FullName, "roms", "amiga", file.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) return path;
            }
            directory = directory.Parent;
        }
        return null;
    }
    private static byte[]? LoadA2091Rom(AmigaProfile profile)
    {
        if (!profile.HasA2091) return null;
        try
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory is not null)
            {
                string dir = Path.Combine(directory.FullName, "roms", "amiga", "a2091");
                string u13 = Path.Combine(dir, "a2091PDMA-07.U13");
                string u12 = Path.Combine(dir, "a2091PDMA-07.U12");
                if (File.Exists(u13) && File.Exists(u12))
                    return AmigaA2091Card.InterleaveU13U12(File.ReadAllBytes(u13), File.ReadAllBytes(u12));
                directory = directory.Parent;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}
