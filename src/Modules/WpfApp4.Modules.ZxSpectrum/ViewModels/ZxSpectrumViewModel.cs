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
    ViewModelBase,
    IZxKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorExpansionController,
    IEmulatorMicrodriveController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IDisposable
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly ZxSpectrumEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly DispatcherTimer? _uiPresentTimer;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private CancellationTokenSource? _emuLoopCts;
    private Thread? _emuThread;
    private uint[] _uiFrameBuffer = [];
    private uint[] _presentFrameBuffer = [];
    private WriteableBitmap? _screenBitmap;
    private ZxSaveState? _quickSaveSlot;
    private long _lastPresentedVersion = -1;
    private readonly FrameBlender _frameBlender = new();
    private long _emuFramesCompleted;
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private volatile bool _isRunningFlag;
    private volatile bool _isUnlimitedSpeedFlag;
    private bool _isSyncingModel;
    private bool _disposed;

    public ZxSpectrumViewModel(
        ZxSpectrumEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null,
        ILogger<ZxSpectrumViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _logger = logger ?? NullLogger<ZxSpectrumViewModel>.Instance;
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "ZX-Audio");

        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        AvailableModels = ZxSpectrumEmulatorSession.AvailableModels;
        AvailableProfileIds = [.. AvailableModels.Select(m => m.Id)];
        AvailablePhosphorModes = Enum.GetValues<MonitorPhosphorMode>();
        Controller = new ZxControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = new Z80DebuggerViewModel(
            title: "ZX Spectrum · Z80 Debugger",
            localizationService: _localizationService,
            isAvailable: () => IsPoweredOn && _session.EnsureInitialized(),
            readRegisters: ReadRegisters,
            readMemory: ReadMemory,
            disassembleAt: DisassembleAt,
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrameFromDebugger,
            toggleBreakpoint: ToggleBreakpoint,
            clearBreakpoints: ClearBreakpoints,
            getBreakpoints: GetBreakpoints,
            defaultMemoryAddressHex: "4000");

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

        Dispatcher? uiDispatcher = Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread);
        if (uiDispatcher is not null)
        {
            _uiPresentTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnUiPresentTick, uiDispatcher);
            _uiPresentTimer.Stop();
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Zx_Title");

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public IReadOnlyList<ZxSpectrumModel> AvailableModels { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; }

    public string SelectedProfileId => SelectedModel.Id;

    public string StateFileExtension => ".zxstate";

    public ZxControllerViewModel Controller { get; }

    public Z80DebuggerViewModel Debugger { get; }

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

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
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool IsPoweredOn { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; }

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; } = MonitorPhosphorMode.Color;

    [ObservableProperty]
    public partial bool IsRecordingWav { get; set; }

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
        if (!IsPoweredOn)
        {
            return;
        }

        IsRunning = true;
        _isRunningFlag = true;
        _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
        _audioPlayer.Start();
        StartEmulationThread();
        _uiPresentTimer?.Start();
    }

    public override void OnNavigatedFrom()
    {
        _uiPresentTimer?.Stop();
        _audioPlayer.Stop();
        StopEmulationThread();
        IsRunning = false;
    }

    partial void OnSelectedSpeedModeChanged(string value)
    {
        bool unlimited = string.Equals(value, SpeedUnlimited, StringComparison.OrdinalIgnoreCase);
        _isUnlimitedSpeedFlag = unlimited;
        _audioPlayer.SetPaused(!_isRunningFlag || unlimited);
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
        OnPropertyChanged(nameof(CanAttachInterface1));
        RefreshMicrodriveState();
        SyncAudioFromSettings(_userSettingsService.Current);
        PersistSelectedProfile(value.Id);
    }

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value)
    {
        _lastPresentedVersion = -1;
        DispatchUi(PresentLatestFrameOnUi);
    }

    partial void OnEnableFrameBlendingChanged(bool value)
    {
        _lastPresentedVersion = -1;
        DispatchUi(PresentLatestFrameOnUi);
    }

    partial void OnShowDebuggerChanged(bool value)
    {
        if (value)
        {
            Debugger.Refresh();
        }
    }

    public string CpuArchitecture => "Zilog Z80";

    public bool IsDebuggerOpen
    {
        get => ShowDebugger;
        set => ShowDebugger = value;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        _ = _session.EnsureInitialized();
        return _session.ReadRegisters();
    }

    public byte[] ReadMemory(ushort address, int length)
    {
        _ = _session.EnsureInitialized();
        return _session.ReadMemory(address, length);
    }

    public string DisassembleAt(ushort address, int instructionCount)
    {
        _ = _session.EnsureInitialized();
        return _session.DisassembleAt(address, instructionCount);
    }

    public void StepInstruction()
    {
        _ = _session.EnsureInitialized();
        _session.StepInstruction();
        RefreshPeripheralState();
        UpdateRomBadge();
        _lastPresentedVersion = -1;
        DispatchUi(PresentLatestFrameOnUi);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    public bool ToggleBreakpoint(ushort address)
    {
        bool added = _session.ToggleBreakpoint(address);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }

        return added;
    }

    public void ClearBreakpoints()
    {
        _session.ClearBreakpoints();
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    public IReadOnlyList<ushort> GetBreakpoints() => _session.GetBreakpoints();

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
        _lastPresentedVersion = -1;
        DispatchUi(PresentLatestFrameOnUi);
        if (hitBreakpoint || _session.BreakpointHit)
        {
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        }
    }

    [RelayCommand]
    private void TogglePower()
    {
        _ = IsPoweredOn ? PowerOff() : PowerOn();
    }

    [RelayCommand]
    private void ToggleRunPause()
    {
        if (!IsPoweredOn)
        {
            _ = PowerOn();
            return;
        }

        _ = IsRunning ? Stop() : Start();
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
        bool wasActive = _emuThread is not null;
        if (wasActive)
        {
            StopEmulationThread();
        }

        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        sessionAction();
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        if (updateStatusFromRoms)
        {
            StatusMessage = _session.HasValidRoms ? string.Empty : MissingRomMessage();
        }

        DispatchUi(PresentLatestFrameOnUi);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }

        if (wasActive && IsPoweredOn)
        {
            IsRunning = true;
            _isRunningFlag = true;
            _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
            StartEmulationThread();
        }
    }

    [RelayCommand]
    private void LoadTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Zx_TapeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty,
            Filter = "ZX Spectrum Tape Images (*.tap;*.tzx)|*.tap;*.tzx|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void InsertDiskFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Amstrad_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty,
            Filter = IsBetaDiskDrive
                ? "TR-DOS Disk Images (*.trd)|*.trd|All files (*.*)|*.*"
                : "ZX Spectrum +3 Disk Images (*.dsk)|*.dsk|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDiskFile() => _ = EjectDisk(0);

    [RelayCommand]
    private void QuickSave()
    {
        _ = ((IEmulatorStateController)this).QuickSave();
    }

    bool IEmulatorStateController.QuickSave()
    {
        if (!IsPoweredOn || !_session.EnsureInitialized())
        {
            return false;
        }

        try
        {
            _quickSaveSlot = _session.CaptureSaveState();
        }
        catch (InvalidOperationException ex)
        {
            StatusMessage = Report(ZxError.From(ex, null, "Zx_ErrorNotInitialized"));
            return false;
        }

        HasQuickSave = true;
        StatusMessage = _localizationService.GetString("Emulator_QuickSavedStatus");
        return true;
    }

    [RelayCommand(CanExecute = nameof(HasQuickSave))]
    private void QuickLoad()
    {
        _ = ((IEmulatorStateController)this).QuickLoad();
    }

    bool IEmulatorStateController.QuickLoad()
    {
        if (!IsPoweredOn || _quickSaveSlot is null)
        {
            return false;
        }

        try
        {
            _session.RestoreSaveState(_quickSaveSlot);
            SyncSelectedModelFromSession();
            UpdateRomBadge();
            SyncAudioFromSettings(_userSettingsService.Current);
            RefreshPeripheralState();
            _lastPresentedVersion = -1;
            DispatchUi(PresentLatestFrameOnUi);
            if (ShowDebugger)
            {
                Debugger.Refresh();
            }

            StatusMessage = _localizationService.GetString("Emulator_QuickLoadedStatus");
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or NotSupportedException)
        {
            StatusMessage = Report(ZxError.From(ex, "F9", "Zx_ErrorBadSnapshot"));
            return false;
        }
    }

    [RelayCommand]
    private void SaveStateFile()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Emulator_SaveStateTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty,
            FileName = $"{MachineId}-state{StateFileExtension}",
            DefaultExt = StateFileExtension,
            Filter = "ZX Spectrum Save State (*.zxstate)|*.zxstate|ZX Spectrum Snapshot (*.sna)|*.sna|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = SaveStateToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void LoadStateFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Emulator_LoadStateTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zxspectrum") ?? string.Empty,
            Filter = "ZX Spectrum States & Snapshots (*.zxstate;*.sna;*.z80)|*.zxstate;*.sna;*.z80|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = LoadStateFromFile(dialog.FileName);
        }
    }

    public bool SaveStateToFile(string filePath)
    {
        if (!IsPoweredOn || string.IsNullOrWhiteSpace(filePath) || !_session.EnsureInitialized())
        {
            return false;
        }

        try
        {
            byte[] bytes = _session.SaveStateToBytes(filePath);
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllBytes(filePath, bytes);
            StatusMessage = _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            StatusMessage = Report(ZxError.From(ex, filePath, "Zx_ErrorFileIo"));
            return false;
        }
    }

    public bool LoadStateFromFile(string filePath)
    {
        if (!IsPoweredOn || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            byte[] data = File.ReadAllBytes(filePath);
            _session.LoadStateFromBytes(filePath, data);
            SyncSelectedModelFromSession();
            UpdateRomBadge();
            SyncAudioFromSettings(_userSettingsService.Current);
            RefreshPeripheralState();
            _lastPresentedVersion = -1;
            DispatchUi(PresentLatestFrameOnUi);
            if (ShowDebugger)
            {
                Debugger.Refresh();
            }

            StatusMessage = _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // The only NotSupportedException from a loader is a Timex .z80 (ZxSaveState.DetectZ80RequiredModel).
            StatusMessage = Report(ZxError.From(ex, filePath, ex is NotSupportedException ? "Zx_ErrorTimexSnapshot" : "Zx_ErrorBadSnapshot"));
            return false;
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
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new()
        {
            Title = "Save Screenshot",
            Filter = "PNG Image (*.png)|*.png|All files (*.*)|*.*",
            DefaultExt = ".png",
            FileName = $"{MachineId}-{DateTime.Now:yyyyMMdd-HHmmss}.png"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void ToggleWavRecording()
    {
        if (IsRecordingWav)
        {
            _ = StopWavRecording();
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = "Record Audio (WAV)",
            Filter = "WAV Audio (*.wav)|*.wav|All files (*.*)|*.*",
            DefaultExt = ".wav",
            FileName = $"{MachineId}-{DateTime.Now:yyyyMMdd-HHmmss}.wav"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = StartWavRecording(dialog.FileName);
        }
    }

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

    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        new(KempstonExpansionId, "Kempston", CanAttachKempston,
            _session.SelectedModel.HasBuiltInKempston || (CanAttachKempston && IsKempstonAttached),
            CanAttachKempston ? null
            : _session.SelectedModel.HasBuiltInKempston ? "The TC2048 has a built-in Kempston port."
            : "The TS2068 has its own two joystick ports."),
        new(MelodikExpansionId, "Melodik", CanAttachMelodik, CanAttachMelodik && IsMelodikAttached,
            CanAttachMelodik ? null : "The selected model has a built-in AY."),
        new(Interface1ExpansionId, "ZX Interface 1", CanAttachInterface1, CanAttachInterface1 && IsInterface1Attached,
            Interface1UnavailableReason)
    ];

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
                return true;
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
        : "The Kempston interface is not attached. Use set_expansion with expansionId=kempston and attached=true.";

    public bool CanAttachMelodik => !_session.SelectedModel.HasAy;

    private const string Interface1ExpansionId = "interface1";
    private const string Interface1SettingKey = "zxspectrum.interface1";

    public bool CanAttachInterface1 => _session.ModelSupportsInterface1 && _session.HasInterface1Rom;

    private string? Interface1UnavailableReason =>
        !_session.ModelSupportsInterface1 ? "Only the 16K, 48K, Spectrum+ and 128K models are supported."
        : !_session.HasInterface1Rom ? "The ROM if1-2.rom (or if1-1.rom) is missing in roms/zxspectrum."
        : null;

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
            Filter = "Microdrive cartridge (*.mdr)|*.mdr",
            DefaultExt = ".mdr",
            FileName = "cartridge.mdr",
            OverwritePrompt = false // an existing file is never overwritten
        };

        if (dialog.ShowDialog() == true)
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
            Filter = "Microdrive cartridge (*.mdr)|*.mdr|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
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

    public bool PowerOn()
    {
        IsPoweredOn = true;
        IsRunning = true;
        _isRunningFlag = true;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        _screenBitmap = null;

        _session.Reset();
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        DispatchUi(PresentLatestFrameOnUi);

        if (_uiPresentTimer is not null)
        {
            _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
            _audioPlayer.Start();
            StartEmulationThread();
            _uiPresentTimer.Start();
        }

        return true;
    }

    public bool PowerOff()
    {
        IsPoweredOn = false;
        IsRunning = false;
        _isRunningFlag = false;
        _uiPresentTimer?.Stop();
        _audioPlayer.Stop();
        StopEmulationThread();
        if (!_session.FlushMicrodrives(out ZxError? saveError))
        {
            _ = CompleteMicrodriveOperation(false, saveError);
        }

        RefreshMicrodriveState();
        ScreenImage = null;
        _screenBitmap = null;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        return true;
    }

    public bool Start()
    {
        if (!IsPoweredOn)
        {
            return PowerOn();
        }

        IsRunning = true;
        _isRunningFlag = true;
        _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
        return true;
    }

    public bool Stop()
    {
        if (!IsPoweredOn)
        {
            return true;
        }

        IsRunning = false;
        _isRunningFlag = false;
        _audioPlayer.SetPaused(true);
        return true;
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

        DispatchUi(ResetMachine);
        return true;
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)
            || !_session.TryCopyLatestFrameForCapture(out uint[] pixels, out int width, out int height))
        {
            return false;
        }

        try
        {
            int pixelCount = width * height;
            if (_frameBlender.PixelCount == pixelCount)
            {
                _frameBlender.Compose(EnableFrameBlending, pixels.AsSpan(0, pixelCount));
            }

            PngFrameExporter.ApplyPhosphorFilter(pixels.AsSpan(0, pixelCount), PhosphorMode);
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

    public bool StartWavRecording(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            _session.StartWavRecording(filePath);
            IsRecordingWav = _session.IsRecordingWav;
            StatusMessage = Path.GetFileName(filePath);
            return IsRecordingWav;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            IsRecordingWav = _session.IsRecordingWav;
            StatusMessage = Report(ZxError.From(ex, filePath, "Zx_ErrorFileIo"));
            return false;
        }
    }

    public string? StopWavRecording()
    {
        string? path = _session.StopWavRecording();
        IsRecordingWav = _session.IsRecordingWav;
        if (!string.IsNullOrWhiteSpace(path))
        {
            StatusMessage = Path.GetFileName(path);
        }

        return path;
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        ZxSpectrumModel? match = AvailableModels.FirstOrDefault(
            m => string.Equals(m.Id, profileId, StringComparison.OrdinalIgnoreCase));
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

    private void StartEmulationThread()
    {
        if (_emuThread is not null)
        {
            return;
        }

        CancellationTokenSource cts = new();
        _emuLoopCts = cts;
        CancellationToken ct = cts.Token;

        Thread thread = new(() => RunEmulationLoop(ct))
        {
            Name = "ZX-EmulatorLoop",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _emuThread = thread;
        thread.Start();
    }

    private void StopEmulationThread()
    {
        _isRunningFlag = false;
        CancellationTokenSource? cts = _emuLoopCts;
        Thread? thread = _emuThread;
        _emuLoopCts = null;
        _emuThread = null;

        if (cts is not null)
        {
            cts.Cancel();
            if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                thread.Join(millisecondsTimeout: 400);
            }

            cts.Dispose();
        }
    }

    private void RunEmulationLoop(CancellationToken ct)
    {
        try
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

            ZxSpectrumModel model = _session.SelectedModel;
            long nextFrameTicks = Stopwatch.GetTimestamp();
            double tickFrequency = Stopwatch.Frequency;
            long framePeriodTicks = (long)Math.Round(tickFrequency * model.FrameTStates / (double)model.ClockHz);

            while (!ct.IsCancellationRequested)
            {
                if (!_isRunningFlag || !_session.IsInitialized)
                {
                    Thread.Sleep(16);
                    nextFrameTicks = Stopwatch.GetTimestamp();
                    continue;
                }

                bool hitBreakpoint = _session.StepAndPublishFrame();
                _ = Interlocked.Increment(ref _emuFramesCompleted);

                if (hitBreakpoint || _session.BreakpointHit)
                {
                    _isRunningFlag = false;
                    _audioPlayer.SetPaused(true);
                    DispatchUi(() =>
                    {
                        IsRunning = false;
                        ShowDebugger = true;
                        Debugger.Refresh();
                        PresentLatestFrameOnUi();
                        StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
                    });
                    nextFrameTicks = Stopwatch.GetTimestamp();
                    continue;
                }

                if (_isUnlimitedSpeedFlag)
                {
                    nextFrameTicks = Stopwatch.GetTimestamp();
                    continue;
                }

                nextFrameTicks += framePeriodTicks;
                long now = Stopwatch.GetTimestamp();
                long remainingTicks = nextFrameTicks - now;
                if (remainingTicks > 0)
                {
                    double remainingMs = remainingTicks * 1000.0 / tickFrequency;
                    if (remainingMs > 2.5)
                    {
                        Thread.Sleep((int)(remainingMs - 2.0));
                    }

                    while (!ct.IsCancellationRequested && !_isUnlimitedSpeedFlag && Stopwatch.GetTimestamp() < nextFrameTicks)
                    {
                        Thread.SpinWait(40);
                    }
                }
                else if (remainingTicks < -framePeriodTicks * 3)
                {
                    nextFrameTicks = now;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnUiPresentTick(object? sender, EventArgs e)
    {
        if (_disposed || !IsPoweredOn)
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

        PresentLatestFrameOnUi();
        RefreshPeripheralState();
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            Debugger.Refresh();
        }

        if (_fpsWatch.ElapsedMilliseconds >= 500)
        {
            long currentFrames = Interlocked.Read(ref _emuFramesCompleted);
            double fps = (currentFrames - _lastFpsFrameCount) / _fpsWatch.Elapsed.TotalSeconds;
            _lastFpsFrameCount = currentFrames;
            _fpsWatch.Restart();

            ZxSpectrumModel model = _session.SelectedModel;
            double nominalFps = (double)model.ClockHz / model.FrameTStates;
            double speedPct = fps / nominalFps * 100.0;
            string modeSuffix = _isUnlimitedSpeedFlag ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"{nominalFps:F0} Hz • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    private void PresentLatestFrameOnUi()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        if (_session.TryCopyPublishedFrame(ref _lastPresentedVersion, ref _uiFrameBuffer, out int width, out int height))
        {
            int pixelCount = width * height;
            if (_presentFrameBuffer.Length != pixelCount)
            {
                _presentFrameBuffer = new uint[pixelCount];
            }

            _frameBlender.Push(_uiFrameBuffer.AsSpan(0, pixelCount), _lastPresentedVersion);
            _frameBlender.Compose(EnableFrameBlending, _presentFrameBuffer.AsSpan(0, pixelCount));

            PngFrameExporter.ApplyPhosphorFilter(_presentFrameBuffer.AsSpan(0, pixelCount), PhosphorMode);
            if (_screenBitmap is null || _screenBitmap.PixelWidth != width || _screenBitmap.PixelHeight != height)
            {
                // ULA renders 352x296 (256x192 active paper/ink + overscan border).
                // Scale vertical DPI so WPF presents the authentic 4:3 CRT aspect ratio with zero CPU cost.
                double dpiY = 96.0 * (height * 4.0) / (width * 3.0);
                _screenBitmap = new WriteableBitmap(width, height, 96.0, dpiY, PixelFormats.Bgra32, null);
                ScreenImage = _screenBitmap;
            }

            _screenBitmap.WritePixels(new Int32Rect(0, 0, width, height), _presentFrameBuffer, width * 4, 0);
        }
    }

    private void RefreshPeripheralState()
    {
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
            ? "Empty"
            : state.IsPlaying
                ? string.Create(CultureInfo.InvariantCulture, $"Playing • {state.ProgressPercent:F0}%")
                : string.Create(CultureInfo.InvariantCulture, $"Stopped • {state.ProgressPercent:F0}%");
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

    private static void DispatchUi(Action action)
    {
        Dispatcher? uiDispatcher = Application.Current?.Dispatcher;
        if (uiDispatcher is null || uiDispatcher.CheckAccess())
        {
            action();
        }
        else if (!uiDispatcher.HasShutdownStarted)
        {
            _ = uiDispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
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
        RefreshMicrodriveState();
        RefreshPeripheralState();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _uiPresentTimer?.Stop();
        _ = _session.StopWavRecording();
        IsRecordingWav = false;
        _audioPlayer.Dispose();
        StopEmulationThread();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
