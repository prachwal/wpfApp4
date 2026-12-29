using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Amiga;

public sealed record AmigaPortDisplayItem(string Label, string Detail, bool IsAvailable);

public sealed partial class AmigaViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorDiskDrives, IEmulatorSerialHost, IEmulatorJoystickController
{
    private readonly AmigaEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private string? _attemptedDiskPath;
    private string? _portsProfileId;
    private string? _portsCultureName;
    private IReadOnlyList<AmigaPortDisplayItem> _rearPanelPorts = [];
    private readonly WinMmPcmPlayer _audioPlayer;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];
    public AmigaViewModel(AmigaEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "amiga", "Nav_Amiga", "724AA1", fullscreenService)
    {
        _session = session; _localization = localization;
        _audioPlayer = new WinMmPcmPlayer(session.ReadStereoSamples, session.SampleRate, "Amiga-Audio", 2);
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
        settings.SettingsChanged += (_, current) => _audioPlayer.UpdateSettings(current.AudioDeviceId, current.AudioVolumePercent, current.AudioMuted);
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
        NotifyPorts();
    }
    public override string StateFileExtension => ".amigastate";
    // Match the exact PAL frame period (141,648 / 7,093,790 s ~= 50.08 Hz) so Paula produces 44,100 Hz 1:1 with WinMM.
    protected override double FramePeriodSeconds => (double)_session.CurrentProfile.ProfileFrameCycles / _session.ClockHz;
    // Amiga demos sync music tightly to 50 Hz PAL frames; avoid 15.6 ms WaitOne jitter that causes audio slowdowns/speedups.
    protected override bool UsesPreciseTiming => true;
    public override string InputLabel => Loc.GetString("Amiga_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override void OnDisposing()
    {
        base.OnDisposing();
        _audioPlayer.Dispose();
        Serial.Dispose();
    }
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("Amiga_RomReady") : Loc.GetString("Amiga_RomMissing");
    public bool IsSideFastRamVisible => _session.IsSideFastRamSupported;
    public bool IsPcmciaSupported => _session.IsPcmciaSupported;
    public IReadOnlyList<AmigaTrapdoorModule> TrapdoorOptions =>
        [.. Enum.GetValues<AmigaTrapdoorModule>().Where(m => _session.CurrentProfile.IsTrapdoorModuleAllowed(m))];
    public IReadOnlyList<AmigaZorroFastRamSize> FastRamOptions { get; } =
        [AmigaZorroFastRamSize.None, AmigaZorroFastRamSize.Fast2M, AmigaZorroFastRamSize.Fast4M, AmigaZorroFastRamSize.Fast8M];
    public IReadOnlyList<AmigaPcmciaCard> PcmciaOptions =>
        [.. Enum.GetValues<AmigaPcmciaCard>().Where(c => _session.CurrentProfile.IsPcmciaCardAllowed(c))];
    public AmigaTrapdoorModule SelectedTrapdoorModule
    {
        get => _session.TrapdoorModule;
        set
        {
            if (_session.TrapdoorModule == value) return;
            if (_session.SetMemoryConfiguration(value, _session.SideFastRam, _session.PcmciaCard))
                NotifyMemory();
        }
    }
    public AmigaZorroFastRamSize SelectedFastRamSize
    {
        get => _session.SideFastRam;
        set
        {
            if (_session.SideFastRam == value) return;
            if (_session.SetMemoryConfiguration(_session.TrapdoorModule, value, _session.PcmciaCard))
                NotifyMemory();
        }
    }
    public AmigaPcmciaCard SelectedPcmciaCard
    {
        get => _session.PcmciaCard;
        set
        {
            if (_session.PcmciaCard == value) return;
            if (_session.SetMemoryConfiguration(_session.TrapdoorModule, _session.SideFastRam, value))
                NotifyMemory();
        }
    }
    public bool IsPcmciaDisabledByFastRam => _session.IsPcmciaDisabledByFastRam;
    public string PcmciaStatus => _session.IsPcmciaDisabledByFastRam
        ? Loc.GetString("Amiga_PcmciaDisabledByFastRam")
        : _session.PcmciaRamKiB > 0
            ? Loc.Format("Amiga_PcmciaSramReady", _session.PcmciaRamKiB)
            : Loc.GetString("Amiga_PcmciaEmpty");
    public string MemorySummary => _session.PcmciaRamKiB > 0
        ? Loc.Format("Amiga_MemorySummaryWithPcmcia", _session.ChipRamKiB, _session.SlowRamKiB, _session.FastRamKiB, _session.PcmciaRamKiB)
        : Loc.Format("Amiga_MemorySummary", _session.ChipRamKiB, _session.SlowRamKiB, _session.FastRamKiB);
    private void NotifyMemory()
    {
        OnPropertyChanged(nameof(IsSideFastRamVisible));
        OnPropertyChanged(nameof(IsPcmciaSupported));
        OnPropertyChanged(nameof(TrapdoorOptions));
        OnPropertyChanged(nameof(PcmciaOptions));
        OnPropertyChanged(nameof(SelectedTrapdoorModule));
        OnPropertyChanged(nameof(SelectedFastRamSize));
        OnPropertyChanged(nameof(SelectedPcmciaCard));
        OnPropertyChanged(nameof(IsPcmciaDisabledByFastRam));
        OnPropertyChanged(nameof(PcmciaStatus));
        OnPropertyChanged(nameof(MemorySummary));
    }
    public IReadOnlyList<AmigaParallelDevice> ParallelDeviceOptions { get; } = Enum.GetValues<AmigaParallelDevice>();
    public AmigaParallelDevice SelectedParallelDevice
    {
        get => _session.ParallelDevice;
        set
        {
            if (_session.ParallelDevice == value) return;
            _session.SetParallelDevice(value);
            OnPropertyChanged(nameof(SelectedParallelDevice));
            OnPropertyChanged(nameof(IsPrinterSelected));
            OnPropertyChanged(nameof(PrinterOutput));
        }
    }
    public bool IsPrinterSelected => _session.ParallelDevice == AmigaParallelDevice.Printer;
    public string PrinterOutput => _session.PrinterOutput;
    [RelayCommand] private void ClearPrinterOutput()
    {
        _session.ClearPrinterOutput();
        OnPropertyChanged(nameof(PrinterOutput));
    }
    public IReadOnlyList<AmigaVideoOutputMode> VideoOutputOptions { get; } = Enum.GetValues<AmigaVideoOutputMode>();
    public AmigaVideoOutputMode SelectedVideoOutputMode
    {
        get => _session.VideoOutputMode;
        set
        {
            if (_session.VideoOutputMode == value) return;
            _session.SetVideoOutputMode(value);
            OnPropertyChanged(nameof(SelectedVideoOutputMode));
        }
    }
    public IReadOnlyList<AmigaPortDisplayItem> RearPanelPorts => _rearPanelPorts;
    protected override bool CanStepFrame => _session.HasRom;
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public bool IsDf0Inserted => _session.DiskPath(0) is not null;
    public bool IsDf1Inserted => _session.DiskPath(1) is not null;
    public bool IsDf2Inserted => _session.DiskPath(2) is not null;
    public bool IsDf3Inserted => _session.DiskPath(3) is not null;
    public bool IsDf0Unsaved => _session.DiskDrives[0].UnsavedChanges;
    public bool IsDf1Unsaved => _session.DiskDrives[1].UnsavedChanges;
    public bool IsDf2Unsaved => _session.DiskDrives[2].UnsavedChanges;
    public bool IsDf3Unsaved => _session.DiskDrives[3].UnsavedChanges;
    public DriveActivity Df0Activity => IsPoweredOn ? _session.GetFloppyActivity(0) : DriveActivity.Idle;
    public DriveActivity Df1Activity => IsPoweredOn ? _session.GetFloppyActivity(1) : DriveActivity.Idle;
    public DriveActivity Df2Activity => IsPoweredOn ? _session.GetFloppyActivity(2) : DriveActivity.Idle;
    public DriveActivity Df3Activity => IsPoweredOn ? _session.GetFloppyActivity(3) : DriveActivity.Idle;
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, up, down, left, right, fire);
    public string Df0Label => Loc.Format("Amiga_DriveLabel", 0, DriveName(0));
    public string Df1Label => Loc.Format("Amiga_DriveLabel", 1, DriveName(1));
    public string Df2Label => Loc.Format("Amiga_DriveLabel", 2, DriveName(2));
    public string Df3Label => Loc.Format("Amiga_DriveLabel", 3, DriveName(3));
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _attemptedDiskPath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.MountedDiskPath };

    // Ticks cover running, state loads, profile and power changes, and the language change.
    protected override void OnMachineTick()
    {
        NotifyDisks();
        NotifyMemory();
        NotifyPorts();
        if (IsPrinterSelected)
            OnPropertyChanged(nameof(PrinterOutput));
    }

    public override bool Stop()
    {
        bool stopped = base.Stop();
        NotifyDisks();
        return stopped;
    }

    // A quick load refused by a disk (in use elsewhere, wrong file) is reported on the status line, not thrown to the caller.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        if (operation == StateOperation.QuickLoad && exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusMessage = _localization.Format("Amiga_StateLoadFailed", exception.Message);
            NotifyDisks();
            return true;
        }

        return base.TryReportStateFailure(operation, exception, filePath);
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        _attemptedDiskPath = filePath;
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyDisks();
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        _attemptedDiskPath = null;
        bool result = _session.EjectDisk(driveIndex);
        NotifyDisks();
        return result;
    }
    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex);
        NotifyDisks();
        return result;
    }

    public bool IsHdfSupported => _session.IsHdfSupported;
    public bool IsHdfInserted => _session.HdfPath is not null;
    public string HdfLabel => _session.HdfPath is { } path ? Path.GetFileName(path) : Loc.GetString("Amiga_NoDisk");
    [RelayCommand] private void InsertHdf()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Amiga_HdfBrowseTitle"),
            Filter = _localization.GetString("Amiga_HdfFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) { _ = _session.AttachHdf(dialog.FileName); NotifyDisks(); }
    }
    [RelayCommand] private void EjectHdf() { _ = _session.EjectHdf(); NotifyDisks(); }
    [RelayCommand] private void InsertDf0() => BrowseAndInsert(0);
    [RelayCommand] private void InsertDf1() => BrowseAndInsert(1);
    [RelayCommand] private void InsertDf2() => BrowseAndInsert(2);
    [RelayCommand] private void InsertDf3() => BrowseAndInsert(3);
    [RelayCommand] private void EjectDf0() => EjectDisk(0);
    [RelayCommand] private void EjectDf1() => EjectDisk(1);
    [RelayCommand] private void EjectDf2() => EjectDisk(2);
    [RelayCommand] private void EjectDf3() => EjectDisk(3);
    [RelayCommand] private void SaveDf0() => SaveDisk(0);
    [RelayCommand] private void SaveDf1() => SaveDisk(1);
    [RelayCommand] private void SaveDf2() => SaveDisk(2);
    [RelayCommand] private void SaveDf3() => SaveDisk(3);

    private void BrowseAndInsert(int drive)
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.Format("Amiga_DiskBrowseTitle", drive),
            Filter = _localization.GetString("Amiga_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, drive);
    }

    private string DriveName(int drive)
    {
        if (_session.DiskPath(drive) is not { } path) return Loc.GetString("Amiga_NoDisk");
        return Path.GetFileName(path) + (_session.DiskDrives[drive].UnsavedChanges ? Loc.GetString("Amiga_Unsaved") : string.Empty);
    }

    private void NotifyPorts()
    {
        string profileId = _session.CurrentProfile.Id;
        string cultureName = _localization.CurrentCulture.Name;
        if (_portsProfileId == profileId && _portsCultureName == cultureName) return;
        _portsProfileId = profileId;
        _portsCultureName = cultureName;
        _rearPanelPorts =
        [
            .. _session.CurrentProfile.GetRearPanelPorts().Select(p =>
                new AmigaPortDisplayItem(
                    _localization.GetString(p.LabelKey),
                    p.DetailKey is { } d ? _localization.GetString(d) : string.Empty,
                    p.IsAvailable))
        ];
        OnPropertyChanged(nameof(RearPanelPorts));
    }

    private void NotifyDisks()
    {
        OnPropertyChanged(nameof(IsDf0Inserted)); OnPropertyChanged(nameof(IsDf1Inserted));
        OnPropertyChanged(nameof(IsDf2Inserted)); OnPropertyChanged(nameof(IsDf3Inserted));
        OnPropertyChanged(nameof(IsDf0Unsaved)); OnPropertyChanged(nameof(IsDf1Unsaved));
        OnPropertyChanged(nameof(IsDf2Unsaved)); OnPropertyChanged(nameof(IsDf3Unsaved));
        OnPropertyChanged(nameof(Df0Activity)); OnPropertyChanged(nameof(Df1Activity));
        OnPropertyChanged(nameof(Df2Activity)); OnPropertyChanged(nameof(Df3Activity));
        OnPropertyChanged(nameof(Df0Label)); OnPropertyChanged(nameof(Df1Label));
        OnPropertyChanged(nameof(Df2Label)); OnPropertyChanged(nameof(Df3Label));
        OnPropertyChanged(nameof(IsHdfSupported)); OnPropertyChanged(nameof(IsHdfInserted)); OnPropertyChanged(nameof(HdfLabel));
        OnPropertyChanged(nameof(MediaError));
    }
}
