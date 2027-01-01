using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Cpc;
using WpfApp4.Modules.Amstrad.Behaviors;
using WpfApp4.Modules.Amstrad.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Main Amstrad CPC 464/6128 MVVM ViewModel hosting the live Gate Array display (50 Hz background thread),
/// AY-3-8912 WinMM audio streaming, floppy disk &amp; cassette controls, GT65 green phosphor mode,
/// and <see cref="IEmulatorRuntimeController"/> automation hooks.
/// </summary>
public sealed partial class AmstradViewModel :
    ProfileConfiguredMachineViewModel,
    ICpcKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IEmulatorExpansionController,
    IEmulatorCopyExpansions,
    IEmulatorPrinterController,
    IEmulatorPrinterNotifications,
    IEmulatorPortsController
{
    public string? DisplayMode => _session.ReadDisplayMode();

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "36-pin Edge Centronics Printer"),
        new("joy", "Joystick", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Atari-standard Joystick (2-in-1 Y-cable)", IsHotPlugSupported: true),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "5-pin DIN Cassette / Built-in Deck"),
        new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "3\" Floppy Disk Interface"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "6-pin DIN RGB + 3.5mm Stereo Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Port", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "50-pin Centronics-style System Expansion Bus")
    ];

    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly CpcEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly PrintoutPreviewViewModel _printout;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private bool _isSyncing;

    private static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    public PrinterPanelViewModel? PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    public IReadOnlyList<string> CopyExpansionIds => PrinterExpansionViewModel.CopyExpansionIds(PrinterExpansionChoices);

    public AmstradViewModel(
        CpcEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread), localizationService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localizationService, PrinterExpansionChoices,
            SetPrinterPanelSelection, "AmstradPrinter", "Amstrad", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        InitializeDisplayOptions(false, MonitorPhosphorMode.Color);
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "CPC-AyAudio");

        AvailableModels = [CpcModel.Cpc6128, CpcModel.Cpc664, CpcModel.Cpc464];
        AvailableProfileIds = AvailableModels.Select(m => m.Key).ToArray();
        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        Controller = new AmstradControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = CreateCpuMonitor(
            title: DebuggerTitle(),
            localizationService: _localizationService,
            defaultMemoryAddressHex: "C000",
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrameFromDebugger,
            isAvailable: () => IsPoweredOn && _session.EnsureInitialized(),
            isRunning: () => IsRunning,
            toggleRunPause: () => ToggleRunPauseCommand.Execute(null));

        _isSyncing = true;
        try
        {
            if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId))
            {
                CpcModel? savedModel = AvailableModels.FirstOrDefault(
                    m => string.Equals(m.Key, savedProfileId, StringComparison.OrdinalIgnoreCase));
                if (savedModel is not null && savedModel != _session.Model)
                {
                    _session.Reconfigure(savedModel);
                }
            }

            SelectedModel = _session.Model;
            HasFloppyController = _session.Model.HasFloppy;
            SelectedSpeedMode = SpeedRealtime;
            GreenMonitor = _session.GreenMonitor;
            PhosphorMode = _session.GreenMonitor ? MonitorPhosphorMode.Green : MonitorPhosphorMode.Color;
            UpdateRomBadge();
            RefreshPeripheralState();
            SyncAudioFromSettings(_userSettingsService.Current);
        }
        finally
        {
            _isSyncing = false;
        }

        _userSettingsService.SettingsChanged += OnUserSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    protected override string ConfigurationMachineId => MachineId;
    protected override IReadOnlyList<FixedMachineProfile> ConfigurationProfiles => [.. AvailableModels.Select(p => new FixedMachineProfile(
        p.Key, p.DisplayName, p.RamKb, CpcMachine.ClockHz,
        [new("system", p.Key == "cpc664" ? ["amstrad-cpc/cpc664.rom", "amstrad-cpc/cpc6128.rom"]
            : [$"amstrad-cpc/{p.Key}.rom"])]))];

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Amstrad_Title");

    public IReadOnlyList<CpcModel> AvailableModels { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public string SelectedProfileId => SelectedModel.Key;

    public IReadOnlyList<EmulatorExpansion> Expansions =>
        [.. Enumerable.Range(0, 2).Select(i =>
        {
            var disk = _session.ReadDisk(i);
            return new EmulatorExpansion($"drive-{(char)('a' + i)}-write",
                _localizationService.GetString(i == 0 ? "Pc_DriveAWritable" : "Pc_DriveBWritable"),
                disk.Path is not null, disk.Writable, null);
        }), .. PrinterExpansionViewModel.CreateExpansions(PrinterExpansionChoices, true, PrinterStatus?.ProfileId)];

    public bool SetExpansionAttached(string id, bool attached)
    {
        int drive = id switch { "drive-a-write" => 0, "drive-b-write" => 1, _ => -1 };
        if (drive < 0) return PrinterExpansionViewModel.SetAttached(id, attached, SetPrinter);
        bool result = _session.SetDiskWritable(drive, attached);
        OnPropertyChanged(nameof(Expansions));
        return result;
    }

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public PrintoutPreviewViewModel Printout => _printout;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout() => _session.ClearPrintout();

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public AmstradControllerViewModel Controller { get; }

    public CpuMonitorViewModel Debugger { get; }

    public bool HasFloppyDrive => SelectedModel.HasFloppy;

    public bool HasTapeDeck => !SelectedModel.HasFloppy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFloppyDrive))]
    [NotifyPropertyChangedFor(nameof(HasTapeDeck))]
    [NotifyPropertyChangedFor(nameof(SelectedProfileId))]
    public partial CpcModel SelectedModel { get; set; }

    [ObservableProperty]
    public partial bool GreenMonitor { get; set; }

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial bool HasFloppyController { get; set; }

    [ObservableProperty]
    public partial string MountedDiskName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDiskInserted { get; set; }

    [ObservableProperty]
    public partial string MountedTapeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTapeLoaded { get; set; }

    [ObservableProperty]
    public partial string TapeStatus { get; set; } = "Stopped";

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = "50 Hz • 0.0 FPS";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = "AY • 80%";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public override void OnNavigatedTo()
    {
        SyncAudioFromSettings(_userSettingsService.Current);
        base.OnNavigatedTo();
    }

    partial void OnSelectedModelChanged(CpcModel value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        bool wasActive = IsLoopActive;
        StopLoop();
        DiscardScreen();

        _session.Reconfigure(value);
        HasFloppyController = value.HasFloppy;
        UpdateRomBadge();
        RefreshPeripheralState();
        StatusMessage = value.DisplayName;

        if (wasActive && IsPoweredOn)
        {
            RequestRun();
            SetAudioPaused(IsUnlimited);
            StartLoop();
        }

        _ = _userSettingsService.UpdateAsync(s =>
        {
            Dictionary<string, string> copy = new(s.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [MachineId] = value.Key
            };
            return s with { MachineProfiles = copy };
        });
    }

    partial void OnGreenMonitorChanged(bool value)
    {
        _session.GreenMonitor = value;
        if (!_isSyncing)
        {
            if (value && PhosphorMode != MonitorPhosphorMode.Green)
            {
                PhosphorMode = MonitorPhosphorMode.Green;
            }
            else if (!value && PhosphorMode == MonitorPhosphorMode.Green)
            {
                PhosphorMode = MonitorPhosphorMode.Color;
            }
        }

        PresentFrame();
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        CpcModel? match = FindProfile(AvailableModels, profileId, m => m.Key);
        if (match is null)
        {
            return false;
        }

        SelectedModel = match;
        return true;
    }

    partial void OnSelectedSpeedModeChanged(string value)
    {
        bool unlimited = string.Equals(value, SpeedUnlimited, StringComparison.OrdinalIgnoreCase);
        IsUnlimited = unlimited;
        SetAudioPaused(!IsRunRequested || unlimited);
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
        PresentFrame();
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    private void StepSingleFrameFromDebugger()
    {
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        PresentFrame();
        Printout.Refresh();
        RefreshPeripheralState();
        UpdateRomBadge();
    }

    [RelayCommand]
    private void ResetMachine()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        bool wasActive = IsLoopActive;
        if (wasActive)
        {
            StopLoop();
        }

        ResetFrameHistory();
        _session.Reset();
        UpdateRomBadge();
        RefreshPeripheralState();
        PresentFrame();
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
    private void InsertDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Amstrad_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            Filter = "Amstrad CPC Disk Images (*.dsk)|*.dsk|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDisk() => _ = EjectDisk(0);

    [RelayCommand]
    private void BootCpm() => _ = SendText("|CPM\r");

    [RelayCommand]
    private void LoadTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Amstrad_TapeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            Filter = "Amstrad CPC Tape Images (*.cdt;*.wav)|*.cdt;*.wav|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void PlayTape() => _ = TapeControl("play");

    [RelayCommand]
    private void StopTape() => _ = TapeControl("stop");

    [RelayCommand]
    private void RewindTape() => _ = TapeControl("rewind");

    [RelayCommand]
    private void EjectTape() => _ = TapeControl("eject");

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

    public string StateFileExtension => ".cpcstate";

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    // A save needs the session initialized; a load only needs the power, as the old code did.
    protected override bool CanUseState(StateOperation operation, string? filePath) =>
        base.CanUseState(operation, filePath)
        && (operation is not (StateOperation.QuickSave or StateOperation.SaveFile) || _session.EnsureInitialized());

    protected override object CaptureQuickState() => _session.CaptureSaveState();

    protected override void RestoreQuickState(object state) => _session.RestoreSaveState((CpcSaveState)state);

    protected override byte[] SerializeState(string filePath) => _session.CaptureSaveState().Serialize();

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.RestoreSaveState(CpcSaveState.Deserialize(data));

    protected override bool CreatesStateFolder => true;

    protected override void AfterStateRestored()
    {
        SyncModelAfterStateRestore();
        SyncConfigurationProfile();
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

    // The old code showed the raw message of a load that could not be read; a save was never caught.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        bool reported = operation switch
        {
            StateOperation.QuickLoad => exception is InvalidOperationException or InvalidDataException,
            StateOperation.LoadFile => exception is IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException,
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
            ? (_localizationService.GetString("Emulator_SaveStateTitle"), "cpc-state.cpcstate", SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty, "Amstrad CPC Save State (*.cpcstate)|*.cpcstate|All files (*.*)|*.*", string.Empty)
            : (_localizationService.GetString("Emulator_LoadStateTitle"), string.Empty, SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty, "Amstrad CPC Save State (*.cpcstate)|*.cpcstate|All files (*.*)|*.*", string.Empty);

    private void SyncModelAfterStateRestore()
    {
        if (SelectedModel != _session.Model)
        {
            _isSyncing = true;
            try
            {
                SelectedModel = _session.Model;
                HasFloppyController = _session.Model.HasFloppy;
            }
            finally
            {
                _isSyncing = false;
            }
        }

        UpdateRomBadge();
        RefreshPeripheralState();
    }

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Amstrad_Title"),
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            FileName = string.Create(CultureInfo.InvariantCulture, $"cpc-{DateTime.Now:yyyyMMdd-HHmmss}.png"),
            Filter = "PNG Image (*.png)|*.png"
        };

        if (FileDialogs.Show(dialog) && SaveScreenshotToFile(dialog.FileName))
        {
            StatusMessage = _localizationService.Format("Emulator_ScreenshotSavedFormat", Path.GetFileName(dialog.FileName));
        }
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !TryComposeScreenshot(out uint[] pixels, out int width, out int height))
        {
            return false;
        }

        return PngFrameExporter.SaveBgra32(filePath, pixels, width, height);
    }

    protected override IWavRecordingSession? WavSession => _session;

    protected override (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => (
        _localizationService.GetString("Amstrad_Title"),
        string.Create(CultureInfo.InvariantCulture, $"cpc-ay-{DateTime.Now:yyyyMMdd-HHmmss}.wav"),
        SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
        "WAV Audio (*.wav)|*.wav");

    protected override void OnWavStarted(string filePath) =>
        StatusMessage = _localizationService.Format("Emulator_WavRecordingFormat", Path.GetFileName(filePath));

    protected override void OnWavStopped(string? filePath)
    {
        if (filePath is not null)
        {
            StatusMessage = _localizationService.Format("Emulator_WavSavedFormat", Path.GetFileName(filePath));
        }
    }

    // The CPC used to let the exception escape; the file error is now reported like the other machines do.
    protected override void OnWavFailed(Exception exception, string filePath) =>
        StatusMessage = _localizationService.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath));

    public void SendTextInput(string text) => _ = _session.TypeAscii(text);

    public string MachineId => "amstrad";

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode == SpeedUnlimited;
        set => SelectedSpeedMode = value ? SpeedUnlimited : SpeedRealtime;
    }

    public IReadOnlyList<int> JoystickPorts => Controller.AvailablePorts;

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (!JoystickPorts.Contains(port))
        {
            return false;
        }

        JoystickButtons buttons = JoystickButtons.None;
        if (up) buttons |= JoystickButtons.Up;
        if (down) buttons |= JoystickButtons.Down;
        if (left) buttons |= JoystickButtons.Left;
        if (right) buttons |= JoystickButtons.Right;
        if (fire) buttons |= JoystickButtons.Fire;
        Controller.SetRemoteJoystick(port, buttons);
        return true;
    }

    public EmulatorRuntimeStatus GetStatus() => new(
        MachineId,
        SelectedModel.DisplayName,
        IsRunning,
        _session.MountedDiskPath,
        _session.MountedTapePath,
        TapeStatus,
        _session.ReadScreenText(),
        IsPoweredOn);

    protected override void OnPoweringOn()
    {
        DiscardScreen();

        _session.Reset();
        UpdateRomBadge();
        RefreshPeripheralState();
        DispatchUi(PresentFrame);
    }

    protected override void OnPoweredOff()
    {
        ClearPicture();
    }

    public bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool ok = _session.InsertDisk(filePath, driveIndex);
        RefreshPeripheralState();
        StatusMessage = ok
            ? Path.GetFileName(filePath)
            : MediaInUseException.Describe(_session.LastError, filePath, _localizationService);
        return ok;
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        bool ok = _session.EjectDisk(driveIndex);
        RefreshPeripheralState();
        StatusMessage = string.Empty;
        return ok;
    }

    public bool LoadTape(string filePath)
    {
        bool ok = _session.LoadTape(filePath);
        RefreshPeripheralState();
        StatusMessage = ok
            ? Path.GetFileName(filePath)
            : MediaInUseException.Describe(_session.LastError, filePath, _localizationService);
        return ok;
    }

    public bool TapeControl(string action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        bool ok = action.ToLowerInvariant() switch
        {
            "play" => _session.PlayTape(),
            "stop" => _session.StopTape(),
            "rewind" => _session.RewindTape(),
            "eject" => _session.EjectTape(),
            _ => false
        };

        RefreshPeripheralState();
        return ok;
    }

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

        if (!PrepareConfiguration()) return false;
        DispatchUi(ResetMachine);
        return true;
    }

    public void StepSingleFrameForTest()
    {
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        RefreshPeripheralState();
        UpdateRomBadge();
    }

    protected override string LoopThreadName => "CPC-EmulatorLoop";

    protected override double FramePeriodSeconds => (double)CpcEmulatorSession.CyclesPer50HzFrame / CpcMachine.ClockHz;

    protected override bool CanStepFrame => _session.IsInitialized;

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override bool PrepareLoop(CancellationToken cancellationToken)
    {
        bool initialized = _session.EnsureInitialized();
        DispatchUi(() =>
        {
            UpdateRomBadge();
            if (!initialized)
            {
                StatusMessage = _session.RomSourceDescription;
            }
        });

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
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        });
    }

    protected override void OnPresentTick()
    {
        if (IsDisposed || !IsPoweredOn)
        {
            return;
        }

        if (IsRunning)
        {
            Controller.PollAndApply();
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

            const double nominalFps = 50.0;
            double speedPct = fps / nominalFps * 100.0;
            string modeSuffix = IsUnlimited ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"50 Hz • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    // Amstrad CPC renders 768x272 (Mode 2 horizontal resolution × 272 PAL scanlines), shown with the 4:3 CRT aspect ratio.
    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height) =>
        _session.TryCopyPublishedFrame(ref version, ref destination, out width, out height);

    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height)
    {
        pixels = [];
        return _session.TryCopyLatestFrame(ref pixels, out width, out height);
    }

    protected override bool FiltersPhosphor(MonitorPhosphorMode mode) => mode is MonitorPhosphorMode.Amber or MonitorPhosphorMode.Monochrome;

    // The green monitor is the session's own mode: the phosphor choice keeps it in step, and both redraw at once.
    protected override void OnDisplayOptionChanged(string propertyName)
    {
        if (_isSyncing)
        {
            return;
        }

        if (propertyName == nameof(PhosphorMode))
        {
            bool shouldBeGreen = PhosphorMode == MonitorPhosphorMode.Green;
            if (GreenMonitor != shouldBeGreen)
            {
                GreenMonitor = shouldBeGreen;
            }

            InvalidateFrame();
            PresentFrame();
        }
        else if (ChangesPicture(propertyName))
        {
            InvalidateFrame();
            PresentFrame();
        }
    }

    private void RefreshPeripheralState()
    {
        OnPropertyChanged(nameof(Expansions));
        (bool hasDisk, string? diskName) = _session.WithFloppyDrive(drive =>
            drive is null ? (false, (string?)null) : (drive.HasDisk, drive.ImageName));

        HasDiskInserted = hasDisk;
        MountedDiskName = hasDisk && !string.IsNullOrWhiteSpace(diskName)
            ? diskName
            : _localizationService.GetString("Amstrad_NoDiskInserted");

        (bool hasTape, string? tapeName, CassetteMode mode) = _session.WithCassette(deck =>
            deck is null ? (false, (string?)null, CassetteMode.Stopped) : (deck.HasTape, deck.ImageName, deck.Mode));

        HasTapeLoaded = hasTape;
        MountedTapeName = hasTape && !string.IsNullOrWhiteSpace(tapeName)
            ? tapeName
            : _localizationService.GetString("Amstrad_NoTapeLoaded");
        TapeStatus = mode.ToString();
    }

    private void UpdateRomBadge()
    {
        RomBadgeText = $"ROM: {_session.RomSourceDescription}";
    }

    private void OnUserSettingsChanged(object? sender, UserSettings settings)
    {
        SyncAudioFromSettings(settings);
        Controller.RefreshFromSettings();
    }

    private void SyncAudioFromSettings(UserSettings settings)
    {
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);
        string badge = settings.AudioMuted
            ? "AY • Muted"
            : string.Create(CultureInfo.InvariantCulture, $"AY • {Math.Clamp(settings.AudioVolumePercent, 0, 100)}%");
        DispatchUi(() => AudioBadgeText = badge);
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
        Debugger.Title = DebuggerTitle();
        RefreshPeripheralState();
    }

    private string DebuggerTitle() => _localizationService.Format("Debugger_Z80TitleFormat", "Amstrad CPC");

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        _session.PrinterChanged -= OnSessionPrinterChanged;
        PrinterPanel?.Dispose();
        _audioPlayer.Dispose();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }

    private bool SetPrinter(string profileId, bool attached)
    {
        bool success = attached
            ? _session.SetPrinter(profileId)
            : PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);
        NotifyPrinterProperties();
        return success;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId)
            ? PrinterStatus is null || _session.SetPrinter(null)
            : _session.SetPrinter(profileId);
        NotifyPrinterProperties();
        return success;
    }

    private void NotifyPrinterProperties()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        PrinterPanel?.Refresh();
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(Expansions));
    }
}
