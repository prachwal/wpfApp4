using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Modules.Kaypro.Behaviors;
using WpfApp4.Modules.Kaypro.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Main Kaypro II / 4 (Z80 CP/M) MVVM ViewModel hosting the live 80×24 CRT display (60 Hz background thread),
/// 1-bit bell WinMM audio streaming, dual 5.25" CP/M floppy drives (A:/B:),
/// and full Phase 1–3 emulator contracts.
/// </summary>
public sealed partial class KayproViewModel :
    MachineViewModelBase,
    IKayproKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorSerialHost,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorProfileSelector,
    IEmulatorConfigurationController,
    IEmulatorExpansionController,
    IEmulatorStateController,
    IEmulatorPrinterController,
    IEmulatorPrinterNotifications,
    IEmulatorPrinterFileOutput,
    IEmulatorDebuggerController,
    IEmulatorPortsController
{
    public IReadOnlyList<EmulatorExpansion> Expansions =>
        [.. Enumerable.Range(0, 2).Select(i =>
        {
            var disk = _session.ReadDisk(i);
            return new EmulatorExpansion($"drive-{(char)('a' + i)}-write",
                _localizationService.GetString(i == 0 ? "Pc_DriveAWritable" : "Pc_DriveBWritable"),
                disk.Path is not null, disk.Writable, null);
        })];

    public bool SetExpansionAttached(string id, bool attached)
    {
        int drive = id switch { "drive-a-write" => 0, "drive-b-write" => 1, _ => -1 };
        if (drive < 0) return false;
        bool result = _session.SetDiskWritable(drive, attached);
        OnPropertyChanged(nameof(Expansions));
        return result;
    }

    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly KayproEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private double _loopFramePeriodSeconds;
    private bool _isSyncingProfile;
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _activeConfiguration;

    public ConfigurationCatalog Catalog => KayproConfigurations.Catalog;
    public IRomSetCatalog RomSets => new ProfileRomSetCatalog(Catalog, _session.MissingRoms);
    public MachineConfiguration Configuration => _configuration ??= KayproConfigurations.For(_session.SelectedProfile);
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _activeConfiguration ??= KayproConfigurations.For(_session.SelectedProfile) : null;
    public string? ConfigurationRefusal { get; private set; }
    public string ConfigurationSummaryText => ConfigurationSummary.Describe(this, Loc);

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial", "Serial (RS-232 SIO)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-25 RS-232C Serial I/O (Z80 SIO)"),
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "36-pin Centronics Printer"),
        new("keyboard", "Keyboard", MachinePortKind.Keyboard, MachinePortGroup.TerminalAscii, "RJ-11 Detachable Serial Keyboard"),
        new("crt-video", "CRT Video", MachinePortKind.Video, MachinePortGroup.CoreAv, "Built-in 9\" Green-Phosphor 80x24 CRT")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("floppy", "Floppy A / B", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Dual 5.25\" CP/M Floppy Drives (A:/B:)")
    ];

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Catalog.Board(configuration.BoardKey) is null) return false;
        _ = ActiveConfiguration;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        return true;
    }

    private bool PrepareConfiguration()
    {
        var configuration = Configuration;
        var profile = Catalog.Presets.FirstOrDefault(item => item.BoardKey == configuration.BoardKey
            && item.Parameter("romSet") == configuration.Parameter("romSet", "builtin")
            && item.NumberParameter(MachineConfiguration.RamParameter) == configuration.NumberParameter(MachineConfiguration.RamParameter) && (configuration.NumberParameter(MachineConfiguration.ClockParameter) is null || item.NumberParameter(MachineConfiguration.ClockParameter) == configuration.NumberParameter(MachineConfiguration.ClockParameter)));
        if (profile is null || !new ConfigurationValidator(Catalog).ValidateForStart(configuration, RomSets).IsValid)
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }
        var selected = AvailableProfiles.Single(item => item.Id == profile.Id);
        if (selected != _session.SelectedProfile)
        {
            ExecuteWithEmulationRestart(() => _session.Reconfigure(selected));
            SyncSelectedProfileFromSession();
            PersistSelectedProfile(selected.Id);
        }
        _activeConfiguration = configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        return true;
    }

    private void SyncConfiguration()
    {
        _configuration = _activeConfiguration = KayproConfigurations.For(_session.SelectedProfile);
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
    }

    /// <summary>The serial port panel.</summary>
    public SerialPortViewModel Serial { get; }

    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    public KayproViewModel(
        KayproEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread))
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        InitializeDisplayOptions(false, MonitorPhosphorMode.Green);
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localizationService, () => true);
        Printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localizationService, [], null,
            "KayproPrinter", "kaypro", showSelector: false, titleKey: "Kaypro_PrinterTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "Kaypro-Audio");

        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        AvailableProfiles = KayproEmulatorSession.AvailableProfiles;
        AvailableProfileIds = [.. AvailableProfiles.Select(p => p.Id)];
        AvailablePhosphorModes = Enum.GetValues<MonitorPhosphorMode>();
        Debugger = CreateCpuMonitor(
            title: DebuggerTitle(),
            localizationService: _localizationService,
            defaultMemoryAddressHex: "3000",
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrameFromDebugger,
            isAvailable: () => IsPoweredOn && _session.EnsureInitialized(),
            isRunning: () => IsRunning,
            toggleRunPause: () => ToggleRunPauseCommand.Execute(null));

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId)
            && !string.IsNullOrWhiteSpace(savedProfileId))
        {
            KayproProfile? savedProfile = AvailableProfiles.FirstOrDefault(
                p => string.Equals(p.Id, savedProfileId, StringComparison.OrdinalIgnoreCase));
            if (savedProfile is not null && !Equals(savedProfile, _session.SelectedProfile))
            {
                _session.Reconfigure(savedProfile);
            }
        }

        _isSyncingProfile = true;
        SelectedProfile = _session.SelectedProfile;
        _isSyncingProfile = false;

        SelectedSpeedMode = SpeedRealtime;
        UpdateBadges();
        RefreshPeripheralState();
        SyncAudioFromSettings(_userSettingsService.Current);

        _userSettingsService.SettingsChanged += OnUserSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => "Kaypro II / 4 (Z80 CP/M)";

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public IReadOnlyList<KayproProfile> AvailableProfiles { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; }

    public string SelectedProfileId => SelectedProfile.Id;

    public string StateFileExtension => ".kayprostate";

    public CpuMonitorViewModel Debugger { get; }

    [ObservableProperty]
    public partial bool HasDiskAInserted { get; set; }

    [ObservableProperty]
    public partial string MountedDiskAName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDiskBInserted { get; set; }

    [ObservableProperty]
    public partial string MountedDiskBName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial KayproProfile SelectedProfile { get; set; } = KayproEmulatorSession.AvailableProfiles[0];

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FontBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = "60 Hz • 0.0 FPS";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public override void OnNavigatedTo()
    {
        SyncAudioFromSettings(_userSettingsService.Current);
        base.OnNavigatedTo();
    }

    partial void OnSelectedSpeedModeChanged(string value)
    {
        bool unlimited = string.Equals(value, SpeedUnlimited, StringComparison.OrdinalIgnoreCase);
        IsUnlimited = unlimited;
        SetAudioPaused(!IsRunRequested || unlimited);
    }

    partial void OnSelectedProfileChanged(KayproProfile value)
    {
        OnPropertyChanged(nameof(SelectedProfileId));
        if (_isSyncingProfile || value is null)
        {
            return;
        }

        ExecuteWithEmulationRestart(() => _session.Reconfigure(value));
        SyncConfiguration();
        PersistSelectedProfile(value.Id);
    }

    protected override void OnDebuggerVisibilityChanged()
    {
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    protected override IMachineDebugSession? DebugSession => _session;

    protected override void RefreshDebugger() => Debugger.Refresh();

    public string CpuArchitecture => "Zilog Z80";

    public void StepInstruction()
    {
        _ = _session.EnsureInitialized();
        _session.StepInstruction();
        RefreshPeripheralState();
        UpdateBadges();
        InvalidateFrame();
        DispatchUi(PresentFrame);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    private void StepSingleFrameFromDebugger()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        _ = _session.EnsureInitialized();
        bool hitBreakpoint = _session.StepAndPublishFrame();
        RefreshPeripheralState();
        UpdateBadges();
        SyncAudioFromSettings(_userSettingsService.Current);
        InvalidateFrame();
        DispatchUi(PresentFrame);
        if (hitBreakpoint || _session.BreakpointHit)
        {
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        }
    }

    [RelayCommand]
    private void ResetMachine()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        ExecuteWithEmulationRestart(_session.Reset);
    }

    private void ExecuteWithEmulationRestart(Action sessionAction)
    {
        bool wasActive = IsLoopActive;
        if (wasActive)
        {
            StopLoop();
        }

        ResetFrameHistory();
        sessionAction();
        UpdateBadges();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();

        DispatchUi(PresentFrame);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }

        if (wasActive && IsPoweredOn)
        {
            RequestRun();
            SetAudioPaused(IsUnlimited);
            StartLoop();
        }
    }

    [RelayCommand]
    private void InsertDiskA() => BrowseAndInsertDisk(0);

    [RelayCommand]
    private void EjectDiskA() => _ = EjectDisk(0);

    [RelayCommand]
    private void InsertDiskB() => BrowseAndInsertDisk(1);

    [RelayCommand]
    private void EjectDiskB() => _ = EjectDisk(1);

    private void BrowseAndInsertDisk(int driveIndex)
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.Format("Kaypro_DiskTitleFormat", driveIndex == 0 ? "A:" : "B:"),
            InitialDirectory = SampleDirectoryLocator.Resolve("kaypro") ?? string.Empty,
            Filter = "Kaypro CP/M Disk Images (*.img;*.ima;*.dsk;*.raw;*.bin)|*.img;*.ima;*.dsk;*.raw;*.bin|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName, driveIndex);
        }
    }

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    // A save needs the session initialized; a load only needs the power, as the old code did.
    protected override bool CanUseState(StateOperation operation, string? filePath) =>
        base.CanUseState(operation, filePath)
        && (operation is not (StateOperation.QuickSave or StateOperation.SaveFile) || _session.EnsureInitialized());

    protected override object CaptureQuickState() => _session.CaptureSaveState();

    protected override void RestoreQuickState(object state) => _session.RestoreSaveState((KayproSaveState)state);

    protected override byte[] SerializeState(string filePath) => _session.SaveStateToBytes();

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.LoadStateFromBytes(data);

    protected override bool CreatesStateFolder => true;

    protected override void AfterStateRestored()
    {
        SyncSelectedProfileFromSession();
        SyncConfiguration();
        UpdateBadges();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        InvalidateFrame();
        DispatchUi(PresentFrame);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    protected override void OnStateSucceeded(StateOperation operation, string filePath) => StatusMessage = operation switch
    {
        StateOperation.QuickSave => _localizationService.GetString("Emulator_QuickSavedStatus"),
        StateOperation.QuickLoad => _localizationService.GetString("Emulator_QuickLoadedStatus"),
        StateOperation.SaveFile => _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath)),
        StateOperation.LoadFile => _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath)),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        bool reported = operation switch
        {
            StateOperation.QuickLoad => exception is InvalidDataException or InvalidOperationException,
            StateOperation.SaveFile => exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException,
            StateOperation.LoadFile => exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException or JsonException or UnauthorizedAccessException,
            _ => false,
        };
        if (reported)
        {
            StatusMessage = exception.Message;
        }

        return reported;
    }

    protected override (string Title, string FileName, string InitialDirectory, string Filter, string DefaultExt)? DescribeStateDialog(bool saving) =>
        saving
            ? (_localizationService.GetString("Emulator_SaveStateTitle"), $"{MachineId}-state{StateFileExtension}", SampleDirectoryLocator.Resolve("kaypro") ?? string.Empty, "Kaypro Save State (*.kayprostate)|*.kayprostate|All files (*.*)|*.*", StateFileExtension)
            : (_localizationService.GetString("Emulator_LoadStateTitle"), string.Empty, SampleDirectoryLocator.Resolve("kaypro") ?? string.Empty, "Kaypro Save State (*.kayprostate)|*.kayprostate|All files (*.*)|*.*", string.Empty);

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Kaypro_ScreenshotTitle"),
            Filter = "PNG Image (*.png)|*.png|All files (*.*)|*.*",
            DefaultExt = ".png",
            FileName = $"{MachineId}-{DateTime.Now:yyyyMMdd-HHmmss}.png"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    protected override IWavRecordingSession? WavSession => _session;

    protected override (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => (
        _localizationService.GetString("Kaypro_WavTitle"),
        $"{MachineId}-{DateTime.Now:yyyyMMdd-HHmmss}.wav",
        string.Empty,
        "WAV Audio (*.wav)|*.wav|All files (*.*)|*.*");

    protected override void OnWavStarted(string filePath) => StatusMessage = Path.GetFileName(filePath);

    protected override void OnWavStopped(string? filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            StatusMessage = Path.GetFileName(filePath);
        }
    }

    protected override void OnWavFailed(Exception exception, string filePath) => StatusMessage = exception.Message;

    [RelayCommand]
    private void SendCommandText()
    {
        if (string.IsNullOrWhiteSpace(CommandInputText))
        {
            return;
        }

        if (SendText(CommandInputText + "\r"))
        {
            CommandInputText = string.Empty; // a refused text stays in the box
        }
    }

    public void SendTextInput(string text) => _ = _session.TypeAscii(text);

    public string MachineId => "kaypro";

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode == SpeedUnlimited;
        set => SelectedSpeedMode = value ? SpeedUnlimited : SpeedRealtime;
    }

    public EmulatorRuntimeStatus GetStatus() => new(
        MachineId,
        SelectedProfile.DisplayName,
        IsRunning,
        _session.MountedDiskPath,
        null,
        null,
        _session.ReadScreenText(),
        IsPoweredOn);

    protected override void OnPoweringOn()
    {
        DiscardScreen();

        _session.Reset();
        UpdateBadges();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        DispatchUi(PresentFrame);
    }

    public override bool PowerOn()
    {
        if (!PrepareConfiguration()) return false;
        return base.PowerOn();
    }

    protected override void OnPoweredOff()
    {
        ClearPicture();
        OnPropertyChanged(nameof(ConfigurationSummaryText));
    }

    public bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool ok = _session.InsertDisk(filePath, driveIndex);
        RefreshPeripheralState();
        if (ok)
        {
            StatusMessage = Path.GetFileName(filePath);
        }
        else if (!string.IsNullOrWhiteSpace(_session.LastError))
        {
            StatusMessage = MediaInUseException.Describe(_session.LastError, filePath, _localizationService);
        }

        return ok;
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        bool ok = _session.EjectDisk(driveIndex);
        RefreshPeripheralState();
        return ok;
    }

    public bool LoadTape(string filePath) => false;

    public bool TapeControl(string action) => false;

    public bool SendText(string text)
    {
        if (string.IsNullOrEmpty(text) || !_session.EnsureInitialized())
        {
            return false;
        }

        return _session.TypeAscii(text);
    }

    public bool Reset()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        if (!PrepareConfiguration()) return true;

        DispatchUi(ResetMachine);
        return true;
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            if (!TryComposeScreenshot(out uint[] pixels, out int width, out int height))
            {
                return false;
            }

            bool saved = PngFrameExporter.SaveBgra32(filePath, pixels, width, height);
            if (saved)
            {
                StatusMessage = Path.GetFileName(filePath);
            }

            return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        KayproProfile? match = FindProfile(AvailableProfiles, profileId, p => p.Id);
        if (match is null)
        {
            return false;
        }

        if (!Equals(SelectedProfile, match))
        {
            SelectedProfile = match;
        }

        return true;
    }

    public void StepSingleFrameForTest()
    {
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        RefreshPeripheralState();
        UpdateBadges();
        SyncAudioFromSettings(_userSettingsService.Current);
    }

    protected override string LoopThreadName => "Kaypro-EmulatorLoop";

    protected override double FramePeriodSeconds => _loopFramePeriodSeconds;

    protected override bool CanStepFrame => _session.IsInitialized;

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override bool PrepareLoop(CancellationToken cancellationToken)
    {
        _ = _session.EnsureInitialized();
        DispatchUi(UpdateBadges);

        // Read once per loop start, as the old loop did: a state load can switch the profile while the loop runs.
        KayproProfile profile = _session.SelectedProfile;
        _loopFramePeriodSeconds = profile.FrameCycles / (double)profile.ClockHz;
        return true;
    }

    protected override bool StepLoopFrame()
    {
        bool hitBreakpoint = _session.StepAndPublishFrame();
        return hitBreakpoint || _session.BreakpointHit;
    }

    protected override void OnBreakpointHit()
    {
        SetAudioPaused(true);
        DispatchUi(() =>
        {
            IsRunning = false;
            ShowDebugger = true;
            Debugger.Refresh();
            PresentFrame();
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        });
    }

    protected override void OnPresentTick()
    {
        Serial.Refresh();
        if (IsDisposed || !IsPoweredOn)
        {
            return;
        }

        PresentFrame();
        RefreshPeripheralState();
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            Debugger.Refresh();
        }

        if (_fpsWatch.ElapsedMilliseconds >= 500)
        {
            long currentFrames = FramesCompleted;
            double fps = (currentFrames - _lastFpsFrameCount) / _fpsWatch.Elapsed.TotalSeconds;
            _lastFpsFrameCount = currentFrames;
            _fpsWatch.Restart();

            KayproProfile profile = _session.SelectedProfile;
            double nominalFps = (double)profile.ClockHz / profile.FrameCycles;
            double speedPct = fps / nominalFps * 100.0;
            string modeSuffix = IsUnlimited ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"60 Hz • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    // Kaypro renders 640x240 (80x24 cells of 8x10 px), shown with the 4:3 CRT aspect ratio.
    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height) =>
        _session.TryCopyPublishedFrame(ref version, ref destination, out width, out height);

    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height) =>
        _session.TryCopyLatestFrameForCapture(out pixels, out width, out height);

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public string PrinterStatusText => PrinterStatus is { } status
        ? _localizationService.Format("Kaypro_PrinterStatus", status.BytesReceived)
            + (status.Overflowed ? _localizationService.GetString("Emulator_PrinterOverflow") : string.Empty)
        : string.Empty;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    /// <summary>The printout tab next to the monitor: the Kaypro's printer is always cabled, so the tab is always there.</summary>
    public PrintoutPreviewViewModel Printout { get; }

    public PrinterPanelViewModel PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    public void ClearPrintout()
    {
        _session.ClearPrintout();
        OnPropertyChanged(nameof(PrinterStatusText));
        PrinterPanel.Refresh();
    }

    [RelayCommand]
    private void SavePrintoutAs() => PrinterPanel.SavePrintoutAsCommand.Execute(null);

    [RelayCommand]
    private void NewSheet() => PrinterPanel.NewSheetCommand.Execute(null);

    public string? PrinterOutputFile => _session.PrinterOutputFile;

    public string PrinterOutputFileText => PrinterOutputFile is { } path
        ? _localizationService.Format("Kaypro_PrinterFileAttached", path)
        : _localizationService.GetString("Kaypro_PrinterFileNone");

    /// <summary>Null detaches. Throws when the file cannot be opened; the MCP tool reports that reason.</summary>
    public void SetPrinterOutputFile(string? filePath)
    {
        _session.SetPrinterOutputFile(filePath);
        OnPropertyChanged(nameof(PrinterOutputFile));
        OnPropertyChanged(nameof(PrinterOutputFileText));
    }

    [RelayCommand]
    private void ChoosePrinterFile()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Kaypro_PrinterFileTitle"),
            FileName = "kaypro-printer.txt",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            OverwritePrompt = false // printing appends, so an existing file is kept, not replaced
        };

        if (FileDialogs.Show(dialog)) AttachPrinterFile(dialog.FileName);
    }

    [RelayCommand]
    private void DetachPrinterFile() => AttachPrinterFile(null);

    private void AttachPrinterFile(string? filePath)
    {
        try
        {
            SetPrinterOutputFile(filePath);
            StatusMessage = PrinterOutputFileText;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusMessage = ex.Message;
        }
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e) => PrinterChanged?.Invoke(this, EventArgs.Empty);

    private void RefreshPeripheralState()
    {
        OnPropertyChanged(nameof(Expansions));
        OnPropertyChanged(nameof(PrinterStatusText));
        PrinterPanel.Refresh();
        Printout.Refresh();
        string? pathA = _session.MountedDiskPathA;
        HasDiskAInserted = !string.IsNullOrWhiteSpace(pathA);
        MountedDiskAName = HasDiskAInserted
            ? Path.GetFileName(pathA!)
            : _localizationService.GetString("Emulator_NoDiskInserted");

        string? pathB = _session.MountedDiskPathB;
        HasDiskBInserted = !string.IsNullOrWhiteSpace(pathB);
        MountedDiskBName = HasDiskBInserted
            ? Path.GetFileName(pathB!)
            : _localizationService.GetString("Emulator_NoDiskInserted");
    }

    private void SyncSelectedProfileFromSession()
    {
        if (Equals(SelectedProfile, _session.SelectedProfile))
        {
            return;
        }

        _isSyncingProfile = true;
        SelectedProfile = _session.SelectedProfile;
        _isSyncingProfile = false;
    }

    private void UpdateBadges()
    {
        RomBadgeText = $"ROM: {_session.RomSourceDescription}";
        FontBadgeText = $"Font: {_session.FontSourceDescription}";
    }

    private void OnUserSettingsChanged(object? sender, UserSettings settings)
    {
        SyncAudioFromSettings(settings);
    }

    private void SyncAudioFromSettings(UserSettings settings)
    {
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);
        string badge = settings.AudioMuted
            ? _localizationService.GetString("Kaypro_AudioBadgeMuted")
            : _localizationService.Format("Kaypro_AudioBadgeFormat", Math.Clamp(settings.AudioVolumePercent, 0, 100));
        DispatchUi(() => AudioBadgeText = badge);
    }

    private void PersistSelectedProfile(string profileId)
    {
        _ = _userSettingsService.UpdateAsync(settings =>
        {
            Dictionary<string, string> profiles = new(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [MachineId] = profileId
            };
            return settings with { MachineProfiles = profiles };
        });
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        Debugger.Title = DebuggerTitle();
        RefreshPeripheralState();
    }

    private string DebuggerTitle() => _localizationService.Format("Debugger_Z80TitleFormat", "Kaypro II/4");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session.PrinterChanged -= OnSessionPrinterChanged;
            PrinterPanel.Dispose();
        }
        Serial.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        IsRecordingWav = false;
        _audioPlayer.Dispose();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
