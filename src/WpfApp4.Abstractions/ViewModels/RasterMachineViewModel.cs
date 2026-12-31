using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// The parts every simple raster machine screen shares: power and transport, the emulation thread, display options,
/// speed, profiles, save states, screenshots and the debugger. Shown by <c>RasterMachineView</c>.
/// </summary>
public abstract partial class RasterMachineViewModel :
    MachineViewModelBase,
    IConsoleKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorTelemetryController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly IRasterMachineSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IWindowFullscreenService _fullscreenService;
    private readonly string _titleKey;
    private uint[] _frame;
    private int _refreshDivider;
    private readonly Stopwatch _fpsWatch = new();
    private long _lastFpsFrames;
    private double _lastFps;
    private bool _isSyncingProfile;

    protected RasterMachineViewModel(
        IRasterMachineSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        string machineId,
        string titleKey,
        string debuggerMemoryAddressHex,
        IWindowFullscreenService? fullscreenService = null)
        // Tylko dispatcher aplikacji: dispatcher przypadkowego wątku testowego uruchomiłby drugi wątek emulacji.
        : base(Application.Current?.Dispatcher)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _fullscreenService = fullscreenService ?? new WindowFullscreenService();
        _titleKey = titleKey;
        _frame = new uint[session.FrameWidth * session.FrameHeight];
        MachineId = machineId;
        InitializeDisplayOptions(true, MonitorPhosphorMode.Color);
        Debugger = CreateCpuMonitor(
            title: DebuggerTitle(),
            localizationService: localizationService,
            defaultMemoryAddressHex: debuggerMemoryAddressHex,
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrame,
            isAvailable: () => IsPoweredOn && DebugSession is not null,
            isRunning: () => IsRunning,
            toggleRunPause: () => ToggleRunPauseCommand.Execute(null));

        if (userSettingsService.Current.MachineProfiles.TryGetValue(machineId, out string? savedId)
            && !string.Equals(savedId, session.SelectedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _ = session.SelectProfile(savedId);
        }

        AvailableProfiles = session.Profiles;
        AvailableProfileIds = [.. session.Profiles.Select(p => p.Id)];
        SyncSelectedProfile();
        UpdateTelemetry(0);
        IsFullScreen = _fullscreenService.IsFullScreen;
        _fullscreenService.FullScreenChanged += OnFullScreenChanged;
        localizationService.LanguageChanged += OnLanguageChanged;
        PropertyChanged += OnConfigurationSummaryChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString(_titleKey);

    public string MachineId { get; }

    public bool HasConfigurationSummary => this is IEmulatorConfigurationController;

    /// <summary>Read-only view of the hardware currently in use, or the saved configuration while off.</summary>
    public string ConfigurationSummaryText
    {
        get
        {
            if (this is not IEmulatorConfigurationController controller) return string.Empty;
            return ConfigurationSummary.Describe(controller, Loc);
        }
    }

    private void OnConfigurationSummaryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "Configuration" or "ActiveConfiguration" or nameof(IsPoweredOn))
            OnPropertyChanged(nameof(ConfigurationSummaryText));
    }

    public string CpuArchitecture => _session.CpuArchitecture;

    /// <summary>Text of the button that opens the compact CPU monitor panel.</summary>
    public virtual string DebuggerButtonText => _localizationService.GetString("Monitor_Button");

    public abstract string StateFileExtension { get; }

    /// <summary>Label of the text box that types into the machine.</summary>
    public abstract string InputLabel { get; }

    public CpuMonitorViewModel Debugger { get; }

    public IReadOnlyList<EmulatorProfileInfo> AvailableProfiles { get; private set; }

    public IReadOnlyList<string> AvailableProfileIds { get; private set; }

    public IReadOnlyList<string> AvailableSpeedModes { get; } = [SpeedRealtime, SpeedUnlimited];

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public IReadOnlyList<MonitorScalingMode> AvailableScalingModes { get; } = Enum.GetValues<MonitorScalingMode>();

    public string SelectedProfileId => _session.SelectedProfileId;

    [ObservableProperty]
    public partial EmulatorProfileInfo? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = string.Empty;

    public EmulatorTelemetrySnapshot? Telemetry => new(
        Math.Round(_lastFps, 2),
        _session.FramesPerSecond,
        _session.FramesPerSecond > 0 ? Math.Round(_lastFps / _session.FramesPerSecond * 100.0, 1) : 0,
        _session.TotalCycles,
        _session.ClockHz);

    [ObservableProperty]
    public partial string PerformanceBadgeText { get; set; } = "0%";

    [ObservableProperty]
    public partial string PerformanceState { get; set; } = "Paused";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDisplayToolbarExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsScreenExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsFullScreen { get; set; }

    public bool HasWavRecording => WavSession is not null;

    public virtual bool UseRightPanelScrollViewer => true;

    public virtual double RightPanelMaxWidth => 440;

    public virtual bool ShowCommandInput => true;

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode == SpeedUnlimited;
        set => SelectedSpeedMode = value ? SpeedUnlimited : SpeedRealtime;
    }

    protected override IMachineDebugSession? DebugSession => _session;

    public override void OnNavigatedTo()
    {
        EnterScreen();
        if (!IsPoweredOn)
        {
            return;
        }

        if (!IsLoopActive)
        {
            _ = Start();
            return;
        }

        // It ran in the background: keep it running or paused as it is.
        SetAudioPaused(!IsRunRequested || IsUnlimited);
        StartAudio();
        Present();
        StartPresentTimer();
    }

    public override bool PowerOn()
    {
        if (!PrepareConfiguration()) return false;
        _session.PowerCycle();
        SyncSelectedProfile();
        OnPropertyChanged(nameof(SelectedProfileId));
        DiscardScreen();
        IsPoweredOn = true;
        return Start();
    }

    public override bool PowerOff()
    {
        StopPresentTimer();
        StopAudio();
        StopLoop();
        IsPoweredOn = false;
        IsRunning = false;
        ClearPicture();
        UpdateTelemetry(_session.TotalCycles);
        return true;
    }

    public override bool Start()
    {
        if (!IsPoweredOn)
        {
            return PowerOn();
        }

        RequestRun();
        _lastFpsFrames = FramesCompleted;
        _fpsWatch.Restart();
        UpdateTelemetry(_session.TotalCycles, _lastFps);
        Present();
        SetAudioPaused(IsUnlimited);

        // Without a dispatcher (unit tests) the machine is stepped explicitly with StepSingleFrame.
        if (HasPresentTimer)
        {
            if (IsOnScreen)
            {
                StartAudio();
            }

            StartLoop();
            if (IsOnScreen)
            {
                StartPresentTimer();
            }
        }

        return true;
    }

    public override bool Stop()
    {
        // Powered off the base does nothing; the machine still reports that it is not running.
        _ = base.Stop();
        IsRunning = false;
        UpdateTelemetry(_session.TotalCycles);
        return true;
    }

    public bool Reset()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        if (!PrepareConfiguration()) return true; // The controller reports its refusal without replacing the machine.
        _session.Reset();
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    public virtual bool InsertDisk(string filePath, int driveIndex = 0) => false;

    public virtual bool EjectDisk(int driveIndex = 0) => false;

    public virtual bool LoadTape(string filePath) => false;

    public virtual bool TapeControl(string action) => false;

    public bool SendText(string text) => IsPoweredOn && !string.IsNullOrEmpty(text) && _session.TypeText(text);

    public void TypeText(string text) => _ = SendText(text);

    public virtual EmulatorRuntimeStatus GetStatus()
    {
        string? disk = null;
        string? tape = null;
        if (_session is IMediaHolder holder)
        {
            lock (MediaLocks.Sync)
            {
                foreach (MediaUse media in holder.MediaInUse)
                {
                    if (media.Slot == "tape") tape = media.Path;
                    if (media.Slot is "drive0" or "disk") disk = media.Path;
                }
            }
        }
        return new(MachineId, SelectedProfile?.DisplayName ?? MachineId, IsRunning, disk, tape, null, _session.ReadScreenText(), IsPoweredOn);
    }

    public bool SelectProfile(string profileId)
    {
        EmulatorProfileInfo? profile = FindProfile(AvailableProfiles, profileId, p => p.Id);
        if (profile is null)
        {
            return false;
        }

        SelectedProfile = profile;
        return string.Equals(_session.SelectedProfileId, profile.Id, StringComparison.Ordinal);
    }

    public void StepInstruction()
    {
        _session.StepInstruction();
        Present();
        RefreshDebugger();
    }

    /// <summary>Runs one frame outside the emulation thread (debugger "frame" button and tests).</summary>
    public void StepSingleFrame()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        bool breakpoint = _session.StepFrame();
        CountFrame();
        if (breakpoint)
        {
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        }

        Present();
        RefreshDebugger();
        OnMachineTick();
    }

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    protected override object CaptureQuickState() => _session.SaveState();

    protected override void RestoreQuickState(object state) => _session.LoadState((byte[])state);

    protected override byte[] SerializeState(string filePath) => _session.SaveState();

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.LoadState(data);

    protected override void AfterStateRestored() => AfterMachineReplaced();

    protected override void OnStateSucceeded(StateOperation operation, string filePath) => StatusMessage = operation switch
    {
        StateOperation.QuickSave => _localizationService.GetString("Emulator_QuickSavedStatus"),
        StateOperation.QuickLoad => _localizationService.GetString("Emulator_QuickLoadedStatus"),
        StateOperation.SaveFile => _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath)),
        StateOperation.LoadFile => _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath)),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    // Some hardware cannot be snapshotted, for example an inserted cartridge: that is shown, not thrown.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        switch (operation)
        {
            case StateOperation.QuickSave when exception is NotSupportedException:
                StatusMessage = _localizationService.GetString("Emulator_StateUnsupportedStatus");
                return true;
            case StateOperation.SaveFile when exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException:
                ReportFileError(filePath);
                return true;
            case StateOperation.LoadFile when exception is IOException or UnauthorizedAccessException or InvalidDataException:
                ReportFileError(filePath);
                return true;
            default:
                return false;
        }
    }

    protected override (string Title, string FileName, string InitialDirectory, string Filter, string DefaultExt)? DescribeStateDialog(bool saving) =>
        saving
            ? (string.Empty, $"{MachineId}{StateFileExtension}", string.Empty, StateFilter, string.Empty)
            : (string.Empty, string.Empty, string.Empty, StateFilter, string.Empty);

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !IsPoweredOn)
        {
            return false;
        }

        _ = TryComposeScreenshot(out uint[] pixels, out int width, out int height);
        try
        {
            return PngFrameExporter.SaveBgra32(filePath, pixels, width, height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    protected override void OnDisposing()
    {
        _localizationService.LanguageChanged -= OnLanguageChanged;
        _fullscreenService.FullScreenChanged -= OnFullScreenChanged;
    }

    /// <summary>Called a few times a second while running, and after a single frame, to refresh machine panels.</summary>
    protected virtual void OnMachineTick()
    {
    }

    protected override string LoopThreadName => $"{MachineId}-EmulatorLoop";

    // Read every frame: a PAL/NTSC profile change alters the rate while the loop runs.
    protected override double FramePeriodSeconds => 1.0 / _session.FramesPerSecond;

    protected override bool StepLoopFrame() => _session.StepFrame();

    protected override bool UsesPreciseTiming => false;

    // Off screen there is no present tick to notice the breakpoint; on screen the tick also opens the debugger.
    protected override void OnBreakpointHit() => DispatchUi(() => IsRunning = false);

    /// <summary>Status shown when a profile cannot be selected.</summary>
    protected virtual string DescribeUnavailableProfile(string profileId) => string.Empty;

    /// <summary>Applies a staged configuration before a reset or power-on.</summary>
    protected virtual bool PrepareConfiguration() => true;

    /// <summary>Synchronizes a controller after selecting a profile on the machine toolbar.</summary>
    protected virtual void OnProfileSelected() { }

    protected void ReportFileError(string filePath) =>
        StatusMessage = _localizationService.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath));

    /// <summary>Draws the current picture, for changes made while the machine is not running.</summary>
    protected void Present() => PresentFrame();

    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height)
    {
        width = _session.FrameWidth;
        height = _session.FrameHeight;
        // A session whose picture changes size with the mode (the PC MCGA: 400 or 480 lines) gets a buffer of the new size; other machines never change it.
        if (_frame.Length != width * height)
        {
            _frame = new uint[width * height];
        }

        destination = _frame;
        return _session.TryRender(ref version, _frame);
    }

    // The old screenshot ignored whether a frame was rendered: it always saved the newest one.
    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height)
    {
        width = _session.FrameWidth;
        height = _session.FrameHeight;
        pixels = new uint[width * height];
        long version = -1;
        _ = _session.TryRender(ref version, pixels);
        return true;
    }

    // Raster machines draw and save synchronously, and a screenshot is not blended.
    protected override bool BlendsScreenshots => false;

    protected override void OnDisplayOptionChanged(string propertyName)
    {
        if (ChangesPicture(propertyName))
        {
            Redraw();
        }
    }

    partial void OnSelectedProfileChanged(EmulatorProfileInfo? value)
    {
        if (_isSyncingProfile || value is null)
        {
            return;
        }

        if (!_session.SelectProfile(value.Id))
        {
            StatusMessage = DescribeUnavailableProfile(value.Id);
            SyncSelectedProfile();
            return;
        }

        OnPropertyChanged(nameof(SelectedProfileId));
        OnProfileSelected();
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        _ = _userSettingsService.UpdateAsync(settings => settings with
        {
            MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [MachineId] = value.Id,
            },
        });
    }

    partial void OnSelectedSpeedModeChanged(string value)
    {
        bool unlimited = value == SpeedUnlimited;
        IsUnlimited = unlimited;
        SetAudioPaused(!IsRunRequested || unlimited);
        OnPropertyChanged(nameof(IsUnlimitedSpeed));
        UpdatePerformanceBadge(_lastFps);
    }

    protected override void OnDebuggerVisibilityChanged() => RefreshDebugger();

    [RelayCommand]
    private void ResetMachine() => _ = Reset();

    [RelayCommand]
    private void ToggleScreenExpanded() => IsScreenExpanded = !IsScreenExpanded;

    [RelayCommand]
    private void ToggleFullScreen() => _fullscreenService.ToggleFullScreen();

    [RelayCommand]
    private void ExitFullScreen() => _fullscreenService.SetFullScreen(false);

    [RelayCommand]
    private void SendCommandText()
    {
        _ = SendText(CommandInputText + "\r");
        CommandInputText = string.Empty;
    }

    protected virtual string TapeRecordingExtension => ".wav";
    protected virtual string TapeRecordingFilter => "WAV (*.wav)|*.wav";

    [RelayCommand]
    private void SaveRecordedTape()
    {
        if (this is not IEmulatorTapeWriter writer) return;
        SaveFileDialog dialog = new()
        {
            Filter = TapeRecordingFilter,
            FileName = $"{MachineId}{TapeRecordingExtension}",
            AddExtension = true,
            DefaultExt = TapeRecordingExtension
        };
        if (FileDialogs.Show(dialog) && !writer.SaveTape(dialog.FileName))
            StatusMessage = Loc.GetString("Tape_SaveFailed");
    }

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new() { Filter = "PNG (*.png)|*.png", FileName = $"{MachineId}.png" };
        if (FileDialogs.Show(dialog))
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void ApplyCrtPreset()
    {
        PhosphorMode = MonitorPhosphorMode.Color;
        EnableFrameBlending = true;
        ShowScanlines = true;
        CrtStrength = 35;
        ColorBleed = 40;
        Saturation = CrtColorFilter.NeutralSaturation;
        PhosphorDecay = 30;
        CrtCurvature = 15;
        CrtGlow = 20;
    }

    [RelayCommand]
    private void ResetDisplayOptions()
    {
        CrtStrength = 0;
        ColorBleed = 0;
        Saturation = CrtColorFilter.NeutralSaturation;
        PhosphorDecay = 0;
        CrtCurvature = 0;
        CrtGlow = 0;
        ScalingMode = MonitorScalingMode.Fit;
    }

    private string StateFilter => $"{Title} (*{StateFileExtension})|*{StateFileExtension}";

    private string DebuggerTitle() => $"{_localizationService.GetString(_titleKey)} · {_session.CpuArchitecture}";

    /// <summary>Replaces the visible profile list (for merged built-in and custom profiles).</summary>
    protected void UpdateAvailableProfiles(IReadOnlyList<EmulatorProfileInfo> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        AvailableProfiles = profiles;
        AvailableProfileIds = [.. profiles.Select(p => p.Id)];
        OnPropertyChanged(nameof(AvailableProfiles));
        OnPropertyChanged(nameof(AvailableProfileIds));
        SyncSelectedProfile();
    }

    private void SyncSelectedProfile()
    {
        _isSyncingProfile = true;
        SelectedProfile = AvailableProfiles.First(p => p.Id == _session.SelectedProfileId);
        _isSyncingProfile = false;
    }

    /// <summary>Redraws and refreshes the screen after the session built a new machine.</summary>
    protected void AfterMachineReplaced()
    {
        SyncSelectedProfile();
        OnPropertyChanged(nameof(SelectedProfileId));
        OnPropertyChanged(nameof(CpuArchitecture));
        Debugger.Title = DebuggerTitle();
        ResetFrameHistory();
        UpdateTelemetry(0);
        Redraw();
        RefreshDebugger();
        OnMachineTick();
    }

    protected override void RefreshDebugger()
    {
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    private void Redraw()
    {
        InvalidateFrame();
        Present();
    }

    protected override void OnPresentTick()
    {
        Present();
        if (++_refreshDivider % 30 != 0)
        {
            return;
        }

        if (_session.BreakpointHit)
        {
            IsRunning = false;
            ShowDebugger = true;
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        }

        long frames = FramesCompleted;
        double fps = _fpsWatch.Elapsed.TotalSeconds > 0 ? (frames - _lastFpsFrames) / _fpsWatch.Elapsed.TotalSeconds : 0;
        _lastFpsFrames = frames;
        _fpsWatch.Restart();
        UpdateTelemetry(_session.TotalCycles, fps);
        RefreshDebugger();
        Printout.Refresh();
        OnMachineTick();
    }

    /// <summary>The printout tab next to the monitor; a machine with a printer overrides it, the others never show it.</summary>
    public virtual PrintoutPreviewViewModel Printout => PrintoutPreviewViewModel.Unavailable;

    public virtual PrinterPanelViewModel? PrinterPanel => null;

    /// <summary>Clock, emulated frames per second (with the share of full speed) and cycles run.</summary>
    public static string FormatTelemetry(int clockHz, double fps, int nominalFps, long cycles) => string.Create(
        CultureInfo.InvariantCulture,
        $"{clockHz / 1_000_000.0:0.###} MHz • {fps:F1} FPS ({fps / nominalFps * 100.0:F0}%) • {cycles / 1_000_000.0:F1}M cyc");

    protected void UpdateTelemetry(long cycles, double fps = 0)
    {
        _lastFps = fps;
        TelemetryText = FormatTelemetry(_session.ClockHz, fps, _session.FramesPerSecond, cycles);
        UpdatePerformanceBadge(fps);
    }

    private void UpdatePerformanceBadge(double fps)
    {
        if (!IsRunRequested || !IsPoweredOn)
        {
            PerformanceState = "Paused";
            PerformanceBadgeText = _localizationService.GetString("Emulator_PerfPaused");
            return;
        }

        double pct = _session.FramesPerSecond > 0 ? fps / _session.FramesPerSecond * 100.0 : 0.0;
        if (IsUnlimitedSpeed)
        {
            PerformanceState = "Unlimited";
            PerformanceBadgeText = string.Create(CultureInfo.InvariantCulture, $"{pct:F0}% MAX");
            return;
        }

        PerformanceBadgeText = string.Create(CultureInfo.InvariantCulture, $"{pct:F0}%");
        PerformanceState = pct >= 98.0 ? "Full" : "Slow";
    }

    private void OnFullScreenChanged(object? sender, bool isFullScreen) => IsFullScreen = isFullScreen;

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(InputLabel));
        OnPropertyChanged(nameof(DebuggerButtonText));
        Debugger.Title = DebuggerTitle();
        UpdatePerformanceBadge(_lastFps);
        OnMachineTick();
    }
}
