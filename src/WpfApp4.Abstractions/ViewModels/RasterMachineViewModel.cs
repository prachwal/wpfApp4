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
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly IRasterMachineSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly FrameBlender _frameBlender = new();
    private readonly string _titleKey;
    private readonly uint[] _frame;
    private WriteableBitmap? _bitmap;
    private byte[]? _quickSaveSlot;
    private long _renderedVersion = -1;
    private int _refreshDivider;
    private readonly Stopwatch _fpsWatch = new();
    private long _lastFpsFrames;
    private bool _isSyncingProfile;

    protected RasterMachineViewModel(
        IRasterMachineSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        string machineId,
        string titleKey,
        string debuggerMemoryAddressHex)
        // Tylko dispatcher aplikacji: dispatcher przypadkowego wątku testowego uruchomiłby drugi wątek emulacji.
        : base(Application.Current?.Dispatcher)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _titleKey = titleKey;
        _frame = new uint[session.FrameWidth * session.FrameHeight];
        MachineId = machineId;
        Debugger = new Mos6502DebuggerViewModel(
            title: DebuggerTitle(),
            localizationService: localizationService,
            isAvailable: () => IsPoweredOn,
            readRegisters: ReadRegisters,
            readMemory: ReadMemory,
            disassembleAt: DisassembleAt,
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrame,
            toggleBreakpoint: ToggleBreakpoint,
            clearBreakpoints: ClearBreakpoints,
            getBreakpoints: GetBreakpoints,
            defaultMemoryAddressHex: debuggerMemoryAddressHex,
            formatRegisters: session.FormatRegisters);

        if (userSettingsService.Current.MachineProfiles.TryGetValue(machineId, out string? savedId)
            && !string.Equals(savedId, session.SelectedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _ = session.SelectProfile(savedId);
        }

        AvailableProfiles = session.Profiles;
        AvailableProfileIds = [.. session.Profiles.Select(p => p.Id)];
        SyncSelectedProfile();
        UpdateTelemetry(0);
        localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString(_titleKey);

    public string MachineId { get; }

    public string CpuArchitecture => _session.CpuArchitecture;

    /// <summary>Text of the button that opens the debugger.</summary>
    public virtual string DebuggerButtonText => _localizationService.GetString("Debugger_Debug6502");

    public abstract string StateFileExtension { get; }

    /// <summary>Label of the text box that types into the machine.</summary>
    public abstract string InputLabel { get; }

    public Mos6502DebuggerViewModel Debugger { get; }

    public IReadOnlyList<EmulatorProfileInfo> AvailableProfiles { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public IReadOnlyList<string> AvailableSpeedModes { get; } = [SpeedRealtime, SpeedUnlimited];

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public string SelectedProfileId => _session.SelectedProfileId;

    [ObservableProperty]
    public partial EmulatorProfileInfo? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; } = true;

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; } = MonitorPhosphorMode.Color;

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode == SpeedUnlimited;
        set => SelectedSpeedMode = value ? SpeedUnlimited : SpeedRealtime;
    }

    public bool IsDebuggerOpen
    {
        get => ShowDebugger;
        set => ShowDebugger = value;
    }

    public virtual bool IsRecordingWav => false;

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
        Present();
        StartPresentTimer();
    }

    public override bool PowerOn()
    {
        _session.PowerCycle();
        _frameBlender.Reset();
        IsPoweredOn = true;
        _bitmap = null;
        _renderedVersion = -1;
        return Start();
    }

    public override bool PowerOff()
    {
        StopPresentTimer();
        StopLoop();
        IsPoweredOn = false;
        IsRunning = false;
        ScreenImage = null;
        _bitmap = null;
        _frameBlender.Reset();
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
        Present();

        // Without a dispatcher (unit tests) the machine is stepped explicitly with StepSingleFrame.
        if (HasPresentTimer)
        {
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

    public virtual EmulatorRuntimeStatus GetStatus() => new(
        MachineId, SelectedProfile?.DisplayName ?? MachineId, IsRunning, null, null, null, _session.ReadScreenText(), IsPoweredOn);

    public bool SelectProfile(string profileId)
    {
        EmulatorProfileInfo? profile = AvailableProfiles.FirstOrDefault(
            p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            return false;
        }

        SelectedProfile = profile;
        return string.Equals(_session.SelectedProfileId, profile.Id, StringComparison.Ordinal);
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters() => _session.ReadRegisters();

    public byte[] ReadMemory(ushort address, int length) => _session.ReadMemory(address, length);

    public string DisassembleAt(ushort address, int instructionCount) => _session.DisassembleAt(address, instructionCount);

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

    public bool ToggleBreakpoint(ushort address)
    {
        bool added = _session.ToggleBreakpoint(address);
        RefreshDebugger();
        return added;
    }

    public void ClearBreakpoints()
    {
        _session.ClearBreakpoints();
        RefreshDebugger();
    }

    public IReadOnlyList<ushort> GetBreakpoints() => _session.GetBreakpoints();

    bool IEmulatorStateController.QuickSave()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        try
        {
            _quickSaveSlot = _session.SaveState();
        }
        catch (NotSupportedException)
        {
            // Some hardware cannot be snapshotted, for example an inserted cartridge.
            StatusMessage = _localizationService.GetString("Emulator_StateUnsupportedStatus");
            return false;
        }

        HasQuickSave = true;
        StatusMessage = _localizationService.GetString("Emulator_QuickSavedStatus");
        return true;
    }

    bool IEmulatorStateController.QuickLoad()
    {
        if (!IsPoweredOn || _quickSaveSlot is null)
        {
            return false;
        }

        _session.LoadState(_quickSaveSlot);
        AfterMachineReplaced();
        StatusMessage = _localizationService.GetString("Emulator_QuickLoadedStatus");
        return true;
    }

    public bool SaveStateToFile(string filePath)
    {
        if (!IsPoweredOn || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            File.WriteAllBytes(filePath, _session.SaveState());
            StatusMessage = _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public bool LoadStateFromFile(string filePath)
    {
        if (!IsPoweredOn || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            _session.LoadState(File.ReadAllBytes(filePath));
            AfterMachineReplaced();
            StatusMessage = _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !IsPoweredOn)
        {
            return false;
        }

        uint[] pixels = new uint[_frame.Length];
        long version = -1;
        _ = _session.TryRender(ref version, pixels);
        PngFrameExporter.ApplyPhosphorFilter(pixels, PhosphorMode);
        try
        {
            return PngFrameExporter.SaveBgra32(filePath, pixels, _session.FrameWidth, _session.FrameHeight);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    // Machines without sound hardware keep these defaults.
    public virtual bool StartWavRecording(string filePath) => false;

    public virtual string? StopWavRecording() => null;

    protected override void OnDisposing() => _localizationService.LanguageChanged -= OnLanguageChanged;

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

    protected void ReportFileError(string filePath) =>
        StatusMessage = _localizationService.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath));

    /// <summary>Draws the current picture, for changes made while the machine is not running.</summary>
    protected void Present()
    {
        if (!IsPoweredOn || !_session.TryRender(ref _renderedVersion, _frame))
        {
            return;
        }

        uint[] output = new uint[_frame.Length];
        _frameBlender.Push(_frame, _renderedVersion);
        _frameBlender.Compose(EnableFrameBlending, output);
        PngFrameExporter.ApplyPhosphorFilter(output, PhosphorMode);

        int width = _session.FrameWidth;
        int height = _session.FrameHeight;
        if (_bitmap is null)
        {
            // Shown with a 4:3 aspect ratio, like the CRT it imitates.
            double dpiY = 96.0 * (height * 4.0) / (width * 3.0);
            _bitmap = new WriteableBitmap(width, height, 96.0, dpiY, PixelFormats.Bgra32, null);
            ScreenImage = _bitmap;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), output, width * 4, 0);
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

    partial void OnSelectedSpeedModeChanged(string value) => IsUnlimited = value == SpeedUnlimited;

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value) => Redraw();

    partial void OnEnableFrameBlendingChanged(bool value) => Redraw();

    partial void OnShowDebuggerChanged(bool value) => RefreshDebugger();

    [RelayCommand]
    private void ResetMachine() => _ = Reset();

    [RelayCommand]
    private void SendCommandText()
    {
        _ = SendText(CommandInputText + "\r");
        CommandInputText = string.Empty;
    }

    [RelayCommand]
    private void QuickSave() => _ = ((IEmulatorStateController)this).QuickSave();

    [RelayCommand(CanExecute = nameof(HasQuickSave))]
    private void QuickLoad() => _ = ((IEmulatorStateController)this).QuickLoad();

    [RelayCommand]
    private void SaveStateFile()
    {
        SaveFileDialog dialog = new() { Filter = StateFilter, FileName = $"{MachineId}{StateFileExtension}" };
        if (dialog.ShowDialog() == true)
        {
            _ = SaveStateToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void LoadStateFile()
    {
        OpenFileDialog dialog = new() { Filter = StateFilter };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadStateFromFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new() { Filter = "PNG (*.png)|*.png", FileName = $"{MachineId}.png" };
        if (dialog.ShowDialog() == true)
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    private string StateFilter => $"{Title} (*{StateFileExtension})|*{StateFileExtension}";

    private string DebuggerTitle() => $"{_localizationService.GetString(_titleKey)} · {_session.CpuArchitecture}";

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
        _frameBlender.Reset();
        UpdateTelemetry(0);
        Redraw();
        RefreshDebugger();
        OnMachineTick();
    }

    private void RefreshDebugger()
    {
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    private void Redraw()
    {
        _renderedVersion = -1;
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
        OnMachineTick();
    }

    /// <summary>Clock, emulated frames per second (with the share of full speed) and cycles run.</summary>
    public static string FormatTelemetry(int clockHz, double fps, int nominalFps, long cycles) => string.Create(
        CultureInfo.InvariantCulture,
        $"{clockHz / 1_000_000.0:0.###} MHz • {fps:F1} FPS ({fps / nominalFps * 100.0:F0}%) • {cycles / 1_000_000.0:F1}M cyc");

    private void UpdateTelemetry(long cycles, double fps = 0) =>
        TelemetryText = FormatTelemetry(_session.ClockHz, fps, _session.FramesPerSecond, cycles);

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(InputLabel));
        OnPropertyChanged(nameof(DebuggerButtonText));
        Debugger.Title = DebuggerTitle();
        OnMachineTick();
    }
}
