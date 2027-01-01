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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Behaviors;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Main ZX Spectrum MVVM ViewModel hosting the live ULA 352x296 display (50 Hz PAL background thread),
/// Beeper + AY-3-8912 WinMM audio streaming, .tap cassette deck controls, Kempston joystick,
/// and <see cref="IEmulatorRuntimeController"/> automation hooks.
/// </summary>
public sealed partial class ZxSpectrumViewModel :
    ProfileConfiguredMachineViewModel,
    IZxKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorCopyExpansions,
    IEmulatorSpectranetStatus,
    IEmulatorMicrodriveController,
    IEmulatorPrinterController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IEmulatorPortsController
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("cassette", "Cassette (EAR / MIC)", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "2x 3.5mm EAR/MIC Tape Interface"),
        new("kempston", "Kempston Joystick", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Kempston / Sinclair Joystick", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "RF / RGB Video + Beeper / AY-3-8912 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion / Microdrive", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "Rear Edge Bus (Interface 1 / Microdrive / Spectranet)")
    ];

    private readonly ZxSpectrumEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private double _loopFramePeriodSeconds;
    private bool _isSyncingModel;

    public ZxSpectrumViewModel(
        ZxSpectrumEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null,
        ILogger<ZxSpectrumViewModel>? logger = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread), localizationService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        Printout = new PrintoutPreviewViewModel(this, _localizationService, printoutFullScreenService);
        InitializeDisplayOptions(false, MonitorPhosphorMode.Color);
        _logger = logger ?? NullLogger<ZxSpectrumViewModel>.Instance;
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "ZX-Audio");

        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        AvailableModels = ZxSpectrumEmulatorSession.AvailableModels;
        AvailableProfileIds = [.. AvailableModels.Select(m => m.Id)];
        AvailablePhosphorModes = Enum.GetValues<MonitorPhosphorMode>();
        Controller = new ZxControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = CreateCpuMonitor(
            title: _localizationService.Format("Debugger_Z80TitleFormat", "ZX Spectrum"),
            localizationService: _localizationService,
            defaultMemoryAddressHex: "4000",
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrameFromDebugger,
            isAvailable: () => IsPoweredOn && _session.EnsureInitialized(),
            isRunning: () => IsRunning,
            toggleRunPause: () => ToggleRunPauseCommand.Execute(null));

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(KempstonSettingKey, out string? savedKempston)
            && string.Equals(savedKempston, KempstonDetached, StringComparison.OrdinalIgnoreCase))
        {
            _session.IsKempstonAttached = false;
        }

        IsKempstonAttached = _session.IsKempstonAttached;

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(MelodikSettingKey, out string? savedMelodik)
            && string.Equals(savedMelodik, MelodikAttached, StringComparison.OrdinalIgnoreCase))
        {
            _session.IsMelodikAttached = true;
        }

        IsMelodikAttached = _session.IsMelodikAttached;

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(Interface1SettingKey, out string? savedInterface1)
            && string.Equals(savedInterface1, "attached", StringComparison.OrdinalIgnoreCase))
        {
            _session.IsInterface1Attached = true;
        }

        IsInterface1Attached = _session.IsInterface1Attached;
        IsZxPrinterAttached = _session.IsZxPrinterAttached;

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId)
            && !string.IsNullOrWhiteSpace(savedProfileId))
        {
            ZxSpectrumModel? savedModel = AvailableModels.FirstOrDefault(
                m => string.Equals(m.Id, savedProfileId, StringComparison.OrdinalIgnoreCase));
            if (savedModel is not null && !Equals(savedModel, _session.SelectedModel))
            {
                _session.Reconfigure(savedModel);
            }
        }

        _isSyncingModel = true;
        SelectedModel = _session.SelectedModel;
        _isSyncingModel = false;

        SelectedSpeedMode = SpeedRealtime;
        UpdateRomBadge();
        RefreshPeripheralState();
        RefreshMicrodriveState();
        SyncAudioFromSettings(_userSettingsService.Current);

        _userSettingsService.SettingsChanged += OnUserSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    protected override string ConfigurationMachineId => MachineId;
    protected override IReadOnlyList<FixedMachineProfile> ConfigurationProfiles => [.. AvailableModels.Select(p => new FixedMachineProfile(
        p.Id, p.DisplayName, p.RamBankCount * 16, p.ClockHz, [new("system", [$"zxspectrum/{p.RomFileName}"])]))];

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Zx_Title");

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public IReadOnlyList<ZxSpectrumModel> AvailableModels { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; }

    public string SelectedProfileId => SelectedModel.Id;

    public string StateFileExtension => ".zxstate";

    public ZxControllerViewModel Controller { get; }

    public CpuMonitorViewModel Debugger { get; }

    public PrintoutPreviewViewModel Printout { get; }

    public string RawPrintoutExtension => ".pbm";

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout() => _session.ClearPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    [ObservableProperty]
    public partial bool HasFloppyDrive { get; set; }

    [ObservableProperty]
    public partial bool IsBetaDiskDrive { get; set; }

    [ObservableProperty]
    public partial bool HasDiskInserted { get; set; }

    [ObservableProperty]
    public partial string MountedDiskName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ZxSpectrumModel SelectedModel { get; set; } = ZxSpectrumEmulatorSession.AvailableModels[0];

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial string MountedTapeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTapeLoaded { get; set; }

    [ObservableProperty]
    public partial bool IsTapePlaying { get; set; }

    [ObservableProperty]
    public partial string TapeStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double TapeProgressPercent { get; set; }

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = "50 Hz • 0.0 FPS";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = "Beeper • 80%";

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

    partial void OnSelectedModelChanged(ZxSpectrumModel value)
    {
        OnPropertyChanged(nameof(SelectedProfileId));
        if (_isSyncingModel || value is null)
        {
            return;
        }

        ExecuteWithEmulationRestart(() => _session.Reconfigure(value), updateStatusFromRoms: true);
        OnPropertyChanged(nameof(CanAttachMelodik));
        OnPropertyChanged(nameof(CanAttachKempston));
        OnPropertyChanged(nameof(IsKempstonPlugged));
        OnPropertyChanged(nameof(JoystickPorts));
        Controller.RefreshFromSettings();
        OnPropertyChanged(nameof(CanAttachInterface1));
        OnPropertyChanged(nameof(CanAttachZxPrinter));
        OnPropertyChanged(nameof(Expansions));
        RefreshSpectranet();
        RefreshMicrodriveState();
        SyncAudioFromSettings(_userSettingsService.Current);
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
        UpdateRomBadge();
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
        UpdateRomBadge();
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

    private void ExecuteWithEmulationRestart(Action sessionAction, bool updateStatusFromRoms = false)
    {
        bool wasActive = IsLoopActive;
        if (wasActive)
        {
            StopLoop();
        }

        ResetFrameHistory();
        sessionAction();
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        if (updateStatusFromRoms)
        {
            StatusMessage = _session.HasValidRoms ? string.Empty : MissingRomMessage();
        }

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
    private void LoadTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Zx_TapeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty,
            Filter = _localizationService.GetString("Zx_TapeFileFilter")
        };

        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void InsertDiskFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Zx_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty,
            Filter = IsBetaDiskDrive
                ? _localizationService.GetString("Zx_TrDosDiskFileFilter")
                : _localizationService.GetString("Zx_Plus3DiskFileFilter")
        };

        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDiskFile() => _ = EjectDisk(0);

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    // A save needs the session initialized; a load only needs the power, as the old code did.
    protected override bool CanUseState(StateOperation operation, string? filePath)
    {
        if (!base.CanUseState(operation, filePath))
        {
            return false;
        }

        if (_session.SpectranetStatus is not null)
        {
            StatusMessage = Describe(new ZxError("Zx_ErrorStateSpectranet"));
            return false;
        }

        return operation is not (StateOperation.QuickSave or StateOperation.SaveFile) || _session.EnsureInitialized();
    }

    protected override object CaptureQuickState() => _session.CaptureSaveState();

    protected override void RestoreQuickState(object state) => _session.RestoreSaveState((ZxSaveState)state);

    protected override byte[] SerializeState(string filePath) => _session.SaveStateToBytes(filePath);

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.LoadStateFromBytes(filePath, data);

    protected override bool CreatesStateFolder => true;

    protected override void AfterStateRestored()
    {
        SyncSelectedModelFromSession();
        SyncConfigurationProfile();
        UpdateRomBadge();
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

    // Each operation maps its own exceptions to a localized ZxError; the path "F9" is the key the old quick load used.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        switch (operation)
        {
            case StateOperation.QuickSave when exception is InvalidOperationException:
                StatusMessage = Report(ZxError.From(exception, null, "Zx_ErrorNotInitialized"));
                return true;
            case StateOperation.QuickLoad when exception is InvalidDataException or InvalidOperationException or NotSupportedException:
                StatusMessage = Report(ZxError.From(exception, "F9", "Zx_ErrorBadSnapshot"));
                return true;
            case StateOperation.SaveFile when exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException:
                StatusMessage = Report(ZxError.From(exception, filePath, "Zx_ErrorFileIo"));
                return true;
            case StateOperation.LoadFile when exception is IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException or NotSupportedException or ArgumentException:
                // The only NotSupportedException from a loader is a Timex .z80 (ZxSaveState.DetectZ80RequiredModel).
                StatusMessage = Report(ZxError.From(exception, filePath, exception is NotSupportedException ? "Zx_ErrorTimexSnapshot" : "Zx_ErrorBadSnapshot"));
                return true;
            default:
                return false;
        }
    }

    protected override (string Title, string FileName, string InitialDirectory, string Filter, string DefaultExt)? DescribeStateDialog(bool saving) =>
        saving
            ? (_localizationService.GetString("Emulator_SaveStateTitle"), $"{MachineId}-state{StateFileExtension}", SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty, _localizationService.GetString("Zx_SaveStateFileFilter"), StateFileExtension)
            : (_localizationService.GetString("Emulator_LoadStateTitle"), string.Empty, SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty, _localizationService.GetString("Zx_LoadStateFileFilter"), string.Empty);

    [RelayCommand]
    private void PlayTape() => _ = TapeControl("play");

    [RelayCommand]
    private void StopTape() => _ = TapeControl("stop");

    [RelayCommand]
    private void RewindTape() => _ = TapeControl("rewind");

    [RelayCommand]
    private void EjectTape() => _ = TapeControl("eject");

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Zx_SaveScreenshotTitle"),
            Filter = _localizationService.GetString("Zx_ScreenshotFileFilter"),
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
        _localizationService.GetString("Zx_RecordWavTitle"),
        $"{MachineId}-{DateTime.Now:yyyyMMdd-HHmmss}.wav",
        string.Empty,
        _localizationService.GetString("Zx_WavFileFilter"));

    protected override void OnWavStarted(string filePath) => StatusMessage = Path.GetFileName(filePath);

    protected override void OnWavStopped(string? filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            StatusMessage = Path.GetFileName(filePath);
        }
    }

    protected override void OnWavFailed(Exception exception, string filePath) =>
        StatusMessage = Report(ZxError.From(exception, filePath, "Zx_ErrorFileIo"));

    [RelayCommand]
    private void SendCommandText()
    {
        if (string.IsNullOrWhiteSpace(CommandInputText))
        {
            return;
        }

        _ = SendText(CommandInputText + "\r");
        CommandInputText = string.Empty;
    }

    public void SendTextInput(string text) => _session.TypeAscii(text);

    public void SetMatrixKey(int row, int col, bool pressed) => _session.SetKey(row, col, pressed);

    public string MachineId => "zxspectrum";

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode == SpeedUnlimited;
        set => SelectedSpeedMode = value ? SpeedUnlimited : SpeedRealtime;
    }

    public IReadOnlyList<int> JoystickPorts => _session.SelectedModel.HasTimexJoysticks ? [1, 2] : [1];

    private const string MelodikSettingKey = "zxspectrum.melodik";
    private const string MelodikAttached = "attached";

    private const string KempstonExpansionId = "kempston";
    private const string MelodikExpansionId = "melodik";
    private const string ZxPrinterExpansionId = "zxprinter";

    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        new(KempstonExpansionId, "Kempston", CanAttachKempston,
            _session.SelectedModel.HasBuiltInKempston || (CanAttachKempston && IsKempstonAttached),
            CanAttachKempston ? null
            : _session.SelectedModel.HasBuiltInKempston ? _localizationService.GetString("Zx_ExpansionKempstonTc2048Unavailable")
            : _localizationService.GetString("Zx_ExpansionKempstonTs2068Unavailable")),
        new(MelodikExpansionId, "Melodik", CanAttachMelodik, CanAttachMelodik && IsMelodikAttached,
            CanAttachMelodik ? null : _localizationService.GetString("Zx_ExpansionMelodikUnavailable")),
        new(Interface1ExpansionId, "ZX Interface 1", CanAttachInterface1, CanAttachInterface1 && IsInterface1Attached,
            Interface1UnavailableReason),
        new(ZxNetExpansionId, "ZX Net", CanConnectZxNet, IsZxNetConnected,
            CanConnectZxNet ? null : _localizationService.GetString("Zx_ExpansionZxNetUnavailable")),
        new(SpectranetExpansionId, "Spectranet", CanAttachSpectranet, CanAttachSpectranet && IsSpectranetAttached,
            SpectranetUnavailableReason),
        new(ZxPrinterExpansionId, "Sinclair ZX Printer", CanAttachZxPrinter, CanAttachZxPrinter && IsZxPrinterAttached,
            CanAttachZxPrinter ? null : _localizationService.GetString("Zx_ExpansionPrinterUnavailable"))
    ];

    public bool CanConnectZxNet => CanAttachInterface1 && IsInterface1Attached;

    /// <summary>The network lead belongs to this copy: plugging every new Spectrum into the net would be wrong.</summary>
    public IReadOnlyList<string> CopyExpansionIds => [ZxNetExpansionId, SpectranetExpansionId, ZxPrinterExpansionId];

    private bool _netLeadWasAttached;

    /// <summary>The network lead. Plugging it does not reset the machine; the station number is set in BASIC.</summary>
    public bool IsZxNetConnected
    {
        get => _session.IsNetCableAttached;
        set
        {
            if (value != IsZxNetConnected && _session.SetNetCableAttached(value))
            {
                RefreshZxNet();
            }
        }
    }

    /// <summary>Who else is on the line; the other machines' cables change it, so it is polled with the peripherals.</summary>
    [ObservableProperty]
    public partial string ZxNetStatusText { get; set; } = string.Empty;

    private void RefreshZxNet()
    {
        if (_session.IsNetCableAttached && !CanConnectZxNet)
        {
            _ = _session.SetNetCableAttached(false); // the socket left with the interface
        }

        ZxNetStatusText = !_session.IsNetCableAttached
            ? _localizationService.GetString("Zx_NetUnplugged")
            : _session.IsNetHeldByAnother ? _localizationService.GetString("Zx_NetHeld")
            : _localizationService.Format("Zx_NetPluggedFormat", _session.NetPeerCount);
        if (_netLeadWasAttached != _session.IsNetCableAttached)
        {
            _netLeadWasAttached = _session.IsNetCableAttached;
            OnPropertyChanged(nameof(Expansions)); // saved with the start page tile
        }

        OnPropertyChanged(nameof(IsZxNetConnected));
        OnPropertyChanged(nameof(CanConnectZxNet));
    }

    public bool SetExpansionAttached(string id, bool attached)
    {
        switch (id)
        {
            case KempstonExpansionId when CanAttachKempston:
                IsKempstonAttached = attached;
                return true;
            case MelodikExpansionId when CanAttachMelodik:
                IsMelodikAttached = attached;
                return true;
            case Interface1ExpansionId when CanAttachInterface1:
                IsInterface1Attached = attached;
                RefreshZxNet();
                return true;
            case SpectranetExpansionId when CanAttachSpectranet:
                IsSpectranetAttached = attached;
                return true;
            case ZxPrinterExpansionId when CanAttachZxPrinter:
                IsZxPrinterAttached = attached;
                return true;
            case ZxNetExpansionId when CanConnectZxNet:
                IsZxNetConnected = attached;
                return IsZxNetConnected == attached;
            default:
                return false;
        }
    }

    public bool CanAttachKempston => _session.SelectedModel.SupportsKempstonInterface;

    /// <summary>What the Kempston checkbox shows: the user's choice, or what the selected machine has built in.</summary>
    public bool IsKempstonPlugged
    {
        get => _session.SelectedModel.HasBuiltInKempston || (CanAttachKempston && IsKempstonAttached);
        set
        {
            if (CanAttachKempston)
            {
                IsKempstonAttached = value;
            }
        }
    }

    private bool HasJoystickHardware => _session.SelectedModel.HasTimexJoysticks
        || _session.SelectedModel.HasBuiltInKempston
        || (CanAttachKempston && IsKempstonAttached);

    public string? JoystickUnavailableReason => HasJoystickHardware
        ? null
        : _localizationService.GetString("Zx_KempstonUnavailableReason");

    public bool CanAttachMelodik => !_session.SelectedModel.HasAy;

    private const string Interface1ExpansionId = "interface1";
    private const string ZxNetExpansionId = "zxnet";
    private const string Interface1SettingKey = "zxspectrum.interface1";

    public bool CanAttachInterface1 => _session.ModelSupportsInterface1 && _session.HasInterface1Rom && !_session.IsSpectranetAttached;

    private string? Interface1UnavailableReason =>
        !_session.ModelSupportsInterface1 ? _localizationService.GetString("Zx_ExpansionInterface1ModelsUnavailable")
        : !_session.HasInterface1Rom ? _localizationService.GetString("Zx_ExpansionInterface1RomUnavailable")
        : _session.IsSpectranetAttached ? _localizationService.GetString("Zx_ExpansionInterface1Conflict")
        : null;

    private const string SpectranetExpansionId = "spectranet";

    public bool CanAttachSpectranet => _session.ModelSupportsSpectranet && _session.HasSpectranetRom && !_session.IsInterface1Attached;

    private string? SpectranetUnavailableReason =>
        !_session.ModelSupportsSpectranet ? _localizationService.GetString("Zx_ExpansionSpectranetModelsUnavailable")
        : !_session.HasSpectranetRom ? _localizationService.GetString("Zx_ExpansionSpectranetRomUnavailable")
        : _session.IsInterface1Attached ? _localizationService.GetString("Zx_ExpansionSpectranetConflict")
        : null;

    public SpectranetStatus? SpectranetStatus => _session.SpectranetStatus;

    public bool CanAttachZxPrinter => _session.ModelSupportsZxPrinter;

    [ObservableProperty]
    public partial bool IsZxPrinterAttached { get; set; }

    partial void OnIsZxPrinterAttachedChanged(bool value)
    {
        _session.IsZxPrinterAttached = value;
        Printout.Refresh();
        OnPropertyChanged(nameof(Expansions));
    }

    [ObservableProperty]
    public partial bool IsSpectranetAttached { get; set; }

    /// <summary>The paging and the sockets change as the machine runs, so this is polled with the peripherals.</summary>
    [ObservableProperty]
    public partial string SpectranetStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PressSpectranetNmiCommand))]
    public partial bool HasSpectranet { get; set; }

    partial void OnIsSpectranetAttachedChanged(bool value)
    {
        if (_session.IsSpectranetAttached == value)
        {
            return;
        }

        _session.IsSpectranetAttached = value;
        if (IsPoweredOn && _session.ModelSupportsSpectranet)
        {
            _ = Reset();
        }

        RefreshSpectranet();
        OnPropertyChanged(nameof(CanAttachInterface1));
        OnPropertyChanged(nameof(CanConnectZxNet));
        OnPropertyChanged(nameof(Expansions)); // saved with the start page tile
    }

    [RelayCommand(CanExecute = nameof(HasSpectranet))]
    private void PressSpectranetNmi() => _ = _session.PressSpectranetNmi();

    private void RefreshSpectranet()
    {
        SpectranetStatus? status = _session.SpectranetStatus;
        HasSpectranet = status is not null;
        SpectranetStatusText = status is null
            ? _localizationService.GetString("Zx_SpectranetOff")
            : string.Join(Environment.NewLine, status.Sockets);
        OnPropertyChanged(nameof(CanAttachSpectranet));
    }

    [ObservableProperty]
    public partial bool IsInterface1Attached { get; set; }

    partial void OnIsInterface1AttachedChanged(bool value)
    {
        if (_session.IsInterface1Attached == value)
        {
            return;
        }

        if (!value && !_session.FlushMicrodrives(out ZxError? saveError))
        {
            // The cartridge stays in the drive with its changes; tell the user why it is still unsaved.
            _ = CompleteMicrodriveOperation(false, saveError);
        }

        _session.IsInterface1Attached = value;
        RefreshSpectranet();
        if (IsPoweredOn && CanAttachInterface1)
        {
            _ = Reset();
        }

        RefreshMicrodriveState();
        PersistMachineSetting(Interface1SettingKey, value ? "attached" : "detached");
    }

    [ObservableProperty]
    public partial string MicrodriveCartridgeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasMicrodrive { get; set; }

    public IReadOnlyList<EmulatorMicrodrive> Microdrives => _session.GetMicrodrives();

    public string? MicrodriveError { get; private set; }

    private readonly ILogger<ZxSpectrumViewModel> _logger;

    private string MissingRomMessage() => Describe(new ZxError("Zx_ErrorMissingRom", _session.SelectedModel.RomFileName));

    /// <summary>The message to show; the technical detail goes to the log, where MCP logs_read can find it.</summary>
    private string Report(ZxError error)
    {
        if (error.Detail is { } detail)
        {
            LogOperationFailed(_logger, error.Key, detail);
        }

        return Describe(error);
    }

    private string Describe(ZxError error)
    {
        object[] arguments = [.. error.Args.Select(a => a is ZxError nested ? Describe(nested) : a)];
        return arguments.Length == 0
            ? _localizationService.GetString(error.Key)
            : _localizationService.Format(error.Key, arguments);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ZX Spectrum operation failed ({ErrorKey}): {Detail}")]
    private static partial void LogOperationFailed(ILogger logger, string errorKey, string detail);

    public bool InsertMicrodriveCartridge(int index, string filePath)
    {
        bool ok = _session.InsertMicrodriveCartridge(index, filePath, out ZxError? error);
        return CompleteMicrodriveOperation(ok, error);
    }

    public bool EjectMicrodriveCartridge(int index)
    {
        bool ok = _session.EjectMicrodriveCartridge(index, out ZxError? error);
        return CompleteMicrodriveOperation(ok, error);
    }

    public bool CreateMicrodriveCartridge(int index, string filePath)
    {
        bool ok = _session.CreateMicrodriveCartridge(index, filePath, out ZxError? error);
        return CompleteMicrodriveOperation(ok, error);
    }

    public bool SaveMicrodriveCartridge(int index)
    {
        bool ok = _session.SaveMicrodriveCartridge(index, out ZxError? error);
        return CompleteMicrodriveOperation(ok, error);
    }

    public bool SetMicrodriveWriteProtection(int index, bool writeProtected)
    {
        bool ok = _session.SetMicrodriveWriteProtection(index, writeProtected, out ZxError? error);
        return CompleteMicrodriveOperation(ok, error);
    }

    [ObservableProperty]
    public partial bool HasMicrodriveCartridge { get; set; }

    [ObservableProperty]
    public partial bool HasUnsavedMicrodriveData { get; set; }

    [ObservableProperty]
    public partial bool IsMicrodriveWriteProtected { get; set; }

    private bool _isRefreshingMicrodrive;

    partial void OnIsMicrodriveWriteProtectedChanged(bool value)
    {
        if (!_isRefreshingMicrodrive)
        {
            _ = SetMicrodriveWriteProtection(0, value);
        }
    }

    [RelayCommand]
    private void NewMicrodriveCartridge()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Zx_MicrodriveNewTitle"),
            Filter = _localizationService.GetString("Zx_MicrodriveFileFilter"),
            DefaultExt = ".mdr",
            FileName = "cartridge.mdr",
            OverwritePrompt = false // an existing file is never overwritten
        };

        if (FileDialogs.Show(dialog))
        {
            _ = CreateMicrodriveCartridge(0, dialog.FileName);
        }
    }

    [RelayCommand]
    private void SaveMicrodrive() => _ = SaveMicrodriveCartridge(0);

    private bool CompleteMicrodriveOperation(bool ok, ZxError? error)
    {
        MicrodriveError = error is null ? null : Report(error);
        StatusMessage = MicrodriveError ?? string.Empty;
        RefreshMicrodriveState();
        return ok;
    }

    private void RefreshMicrodriveState()
    {
        IReadOnlyList<EmulatorMicrodrive> drives = _session.GetMicrodrives();
        HasMicrodrive = drives.Count > 0;
        EmulatorMicrodrive? first = drives.Count > 0 && drives[0].CartridgeName is not null ? drives[0] : null;
        MicrodriveCartridgeName = first?.CartridgeName ?? _localizationService.GetString("Zx_MicrodriveEmpty");
        HasMicrodriveCartridge = first is not null;
        HasUnsavedMicrodriveData = first?.HasUnsavedChanges ?? false;
        _isRefreshingMicrodrive = true;
        IsMicrodriveWriteProtected = first?.IsWriteProtected ?? false;
        _isRefreshingMicrodrive = false;
    }

    [RelayCommand]
    private void BrowseMicrodriveCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Zx_MicrodriveBrowseTitle"),
            Filter = _localizationService.GetString("Zx_MicrodriveOpenFileFilter")
        };

        if (FileDialogs.Show(dialog))
        {
            _ = InsertMicrodriveCartridge(0, dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectMicrodrive() => _ = EjectMicrodriveCartridge(0);

    /// <summary>User preference; kept while a model with a built-in AY is selected.</summary>
    [ObservableProperty]
    public partial bool IsMelodikAttached { get; set; }

    partial void OnIsMelodikAttachedChanged(bool value)
    {
        if (_session.IsMelodikAttached == value)
        {
            return;
        }

        _session.IsMelodikAttached = value;
        if (IsPoweredOn && CanAttachMelodik)
        {
            _ = Reset();
        }

        SyncAudioFromSettings(_userSettingsService.Current);
        PersistMachineSetting(MelodikSettingKey, value ? MelodikAttached : "detached");
    }

    private const string KempstonSettingKey = "zxspectrum.kempston";
    private const string KempstonDetached = "detached";

    [ObservableProperty]
    public partial bool IsKempstonAttached { get; set; } = true;

    partial void OnIsKempstonAttachedChanged(bool value)
    {
        // The session already matches while the saved value is being loaded.
        if (_session.IsKempstonAttached == value)
        {
            return;
        }

        _session.IsKempstonAttached = value;
        OnPropertyChanged(nameof(IsKempstonPlugged));
        if (IsPoweredOn)
        {
            _ = Reset();
        }

        PersistMachineSetting(KempstonSettingKey, value ? "attached" : KempstonDetached);
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (!HasJoystickHardware || !JoystickPorts.Contains(port))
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
        ZxSpectrumEmulatorSession.ReadScreenText(),
        IsPoweredOn);

    protected override void OnPoweringOn()
    {
        DiscardScreen();

        _session.Reset();
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        DispatchUi(PresentFrame);
    }

    protected override void OnPoweredOff()
    {
        _session.ReleaseNetHold();
        if (!_session.FlushMicrodrives(out ZxError? saveError))
        {
            _ = CompleteMicrodriveOperation(false, saveError);
        }

        RefreshMicrodriveState();
        ClearPicture();
    }

    public bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool ok = _session.InsertDisk(filePath, driveIndex);
        RefreshPeripheralState();
        if (ok)
        {
            StatusMessage = Path.GetFileName(filePath);
        }
        else if (_session.LastError is { } failure)
        {
            StatusMessage = Report(failure);
        }

        return ok;
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        bool ok = _session.EjectDisk(driveIndex);
        RefreshPeripheralState();
        return ok;
    }

    public bool LoadTape(string filePath)
    {
        bool ok = _session.LoadTape(filePath);
        RefreshPeripheralState();
        StatusMessage = ok
            ? Path.GetFileName(filePath)
            : _session.LastError is { } failure ? Report(failure) : string.Empty;
        return ok;
    }

    public bool TapeControl(string action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        bool ok = action.ToUpperInvariant() switch
        {
            "PLAY" => _session.TapePlay(),
            "STOP" => _session.TapeStop(),
            "REWIND" => _session.TapeRewind(),
            "EJECT" => _session.TapeEject(),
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

        _session.TypeAscii(text);
        return true;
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
            StatusMessage = Report(ZxError.From(ex, filePath, "Zx_ErrorFileIo"));
            return false;
        }
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        ZxSpectrumModel? match = FindProfile(AvailableModels, profileId, m => m.Id);
        if (match is null)
        {
            return false;
        }

        if (!Equals(SelectedModel, match))
        {
            SelectedModel = match;
        }

        return true;
    }

    public void StepSingleFrameForTest()
    {
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        RefreshPeripheralState();
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
    }

    protected override string LoopThreadName => "ZX-EmulatorLoop";

    protected override double FramePeriodSeconds => _loopFramePeriodSeconds;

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
                StatusMessage = MissingRomMessage();
            }
        });

        // Read once per loop start, as the old loop did: a snapshot load can switch the model while the loop runs.
        ZxSpectrumModel model = _session.SelectedModel;
        _loopFramePeriodSeconds = model.FrameTStates / (double)model.ClockHz;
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
        if (IsDisposed || !IsPoweredOn)
        {
            return;
        }

        if (HasMicrodriveCartridge)
        {
            HasUnsavedMicrodriveData = _session.HasUnsavedMicrodriveData;
        }

        if (IsRunning)
        {
            Controller.PollAndApply();
        }

        PresentFrame();
        RefreshPeripheralState();
        Printout.Refresh();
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

            ZxSpectrumModel model = _session.SelectedModel;
            double nominalFps = (double)model.ClockHz / model.FrameTStates;
            double speedPct = fps / nominalFps * 100.0;
            string modeSuffix = IsUnlimited ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"{nominalFps:F0} Hz • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    // ULA renders 352x296 (256x192 active paper/ink + overscan border), shown with the 4:3 CRT aspect ratio.
    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height) =>
        _session.TryCopyPublishedFrame(ref version, ref destination, out width, out height);

    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height) =>
        _session.TryCopyLatestFrameForCapture(out pixels, out width, out height);

    private void RefreshPeripheralState()
    {
        RefreshZxNet();
        RefreshSpectranet();
        RefreshMicrodriveState();
        HasFloppyDrive = _session.SelectedModel.HasFloppyDrive;
        IsBetaDiskDrive = _session.SelectedModel.HasBetaDisk;
        HasDiskInserted = !string.IsNullOrWhiteSpace(_session.MountedDiskPath);
        MountedDiskName = HasDiskInserted
            ? Path.GetFileName(_session.MountedDiskPath!)
            : _localizationService.GetString("Emulator_NoDiskInserted");

        ZxTapeState state = _session.GetTapeState();
        HasTapeLoaded = state.HasTape;
        IsTapePlaying = state.IsPlaying;
        TapeProgressPercent = state.ProgressPercent;
        MountedTapeName = state.HasTape && !string.IsNullOrWhiteSpace(state.TapeName)
            ? state.TapeName
            : _localizationService.GetString("Zx_NoTapeLoaded");
        TapeStatus = !state.HasTape
            ? _localizationService.GetString("Zx_TapeEmptyStatus")
            : state.IsPlaying
                ? _localizationService.Format("Zx_TapePlayingStatusFormat", state.ProgressPercent.ToString("F0", CultureInfo.InvariantCulture))
                : _localizationService.Format("Zx_TapeStoppedStatusFormat", state.ProgressPercent.ToString("F0", CultureInfo.InvariantCulture));
    }

    private void SyncSelectedModelFromSession()
    {
        if (Equals(SelectedModel, _session.SelectedModel))
        {
            return;
        }

        _isSyncingModel = true;
        SelectedModel = _session.SelectedModel;
        _isSyncingModel = false;
    }

    private void UpdateRomBadge()
    {
        RomBadgeText = $"ROM: {(_session.HasValidRoms ? _session.RomSourceDescription : _localizationService.GetString("Zx_RomMissingBadge"))}";
    }

    private void OnUserSettingsChanged(object? sender, UserSettings settings)
    {
        SyncAudioFromSettings(settings);
        Controller.RefreshFromSettings();
    }

    private void SyncAudioFromSettings(UserSettings settings)
    {
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);
        string chipLabel = _session.SelectedModel.HasAy ? "AY + Beeper"
            : _session.IsMelodikAttached ? "Melodik AY + Beeper"
            : "Beeper";
        string badge = settings.AudioMuted
            ? $"{chipLabel} • Muted"
            : string.Create(CultureInfo.InvariantCulture, $"{chipLabel} • {Math.Clamp(settings.AudioVolumePercent, 0, 100)}%");
        DispatchUi(() => AudioBadgeText = badge);
    }

    private void PersistSelectedProfile(string profileId) => PersistMachineSetting(MachineId, profileId);

    private void PersistMachineSetting(string key, string value)
    {
        _ = _userSettingsService.UpdateAsync(settings =>
        {
            Dictionary<string, string> profiles = new(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [key] = value
            };
            return settings with { MachineProfiles = profiles };
        });
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
        Debugger.Title = _localizationService.Format("Debugger_Z80TitleFormat", "ZX Spectrum");
        RefreshPeripheralState();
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
