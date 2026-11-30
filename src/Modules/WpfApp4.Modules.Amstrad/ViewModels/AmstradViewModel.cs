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
    ViewModelBase,
    ICpcKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IDisposable
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly CpcEmulatorSession _session;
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
    private long _lastPresentedVersion = -1;
    private readonly FrameBlender _frameBlender = new();
    private long _emuFramesCompleted;
    private long _lastFpsFrameCount;
    private volatile bool _isRunningFlag;
    private volatile bool _isUnlimitedSpeedFlag;
    private CpcSaveState? _quickSaveSlot;
    private int _debuggerRefreshDivider;
    private bool _isSyncing;
    private bool _disposed;

    public AmstradViewModel(
        CpcEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "CPC-AyAudio");

        AvailableModels = [CpcModel.Cpc6128, CpcModel.Cpc464];
        AvailableProfileIds = AvailableModels.Select(m => m.Key).ToArray();
        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        Controller = new AmstradControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = new Z80DebuggerViewModel(
            title: _localizationService.Format("Debugger_Z80TitleFormat", "Amstrad CPC"),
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
            defaultMemoryAddressHex: "C000");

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

        Dispatcher? uiDispatcher = Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread);
        if (uiDispatcher is not null)
        {
            _uiPresentTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnUiPresentTick, uiDispatcher);
            _uiPresentTimer.Stop();
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Amstrad_Title");

    public IReadOnlyList<CpcModel> AvailableModels { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public string SelectedProfileId => SelectedModel.Key;

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public AmstradControllerViewModel Controller { get; }

    public Z80DebuggerViewModel Debugger { get; }

    public bool HasFloppyDrive => SelectedModel.HasFloppy;

    public bool HasTapeDeck => !SelectedModel.HasFloppy;

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool IsPoweredOn { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFloppyDrive))]
    [NotifyPropertyChangedFor(nameof(HasTapeDeck))]
    [NotifyPropertyChangedFor(nameof(SelectedProfileId))]
    public partial CpcModel SelectedModel { get; set; }

    [ObservableProperty]
    public partial bool GreenMonitor { get; set; }

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; } = MonitorPhosphorMode.Color;

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; }

    [ObservableProperty]
    public partial bool IsRecordingWav { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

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

    partial void OnSelectedModelChanged(CpcModel value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        bool wasActive = _emuThread is not null;
        StopEmulationThread();
        _screenBitmap = null;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();

        _session.Reconfigure(value);
        HasFloppyController = value.HasFloppy;
        UpdateRomBadge();
        RefreshPeripheralState();
        StatusMessage = value.DisplayName;

        if (wasActive && IsPoweredOn)
        {
            IsRunning = true;
            _isRunningFlag = true;
            _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
            StartEmulationThread();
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

        PresentLatestFrameOnUi();
    }

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value)
    {
        if (_isSyncing)
        {
            return;
        }

        bool shouldBeGreen = value == MonitorPhosphorMode.Green;
        if (GreenMonitor != shouldBeGreen)
        {
            GreenMonitor = shouldBeGreen;
        }

        _lastPresentedVersion = -1;
        PresentLatestFrameOnUi();
    }

    partial void OnEnableFrameBlendingChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _lastPresentedVersion = -1;
        PresentLatestFrameOnUi();
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        CpcModel? match = AvailableModels.FirstOrDefault(
            m => string.Equals(m.Key, profileId, StringComparison.OrdinalIgnoreCase));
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
        _isUnlimitedSpeedFlag = unlimited;
        _audioPlayer.SetPaused(!_isRunningFlag || unlimited);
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
        PresentLatestFrameOnUi();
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
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        PresentLatestFrameOnUi();
        RefreshPeripheralState();
        UpdateRomBadge();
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

        bool wasActive = _emuThread is not null;
        if (wasActive)
        {
            StopEmulationThread();
        }

        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        _session.Reset();
        UpdateRomBadge();
        RefreshPeripheralState();
        PresentLatestFrameOnUi();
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
    private void InsertDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Amstrad_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            Filter = "Amstrad CPC Disk Images (*.dsk)|*.dsk|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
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

        if (dialog.ShowDialog() == true)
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

        _ = SendText(CommandInputText + "\r");
        CommandInputText = string.Empty;
    }

    public string StateFileExtension => ".cpcstate";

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

        _quickSaveSlot = _session.CaptureSaveState();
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
            SyncModelAfterStateRestore();
            _lastPresentedVersion = -1;
            DispatchUi(PresentLatestFrameOnUi);
            if (ShowDebugger)
            {
                Debugger.Refresh();
            }

            StatusMessage = _localizationService.GetString("Emulator_QuickLoadedStatus");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool SaveStateToFile(string filePath)
    {
        if (!IsPoweredOn || string.IsNullOrWhiteSpace(filePath) || !_session.EnsureInitialized())
        {
            return false;
        }

        byte[] bytes = _session.CaptureSaveState().Serialize();
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(filePath, bytes);
        StatusMessage = _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath));
        return true;
    }

    public bool LoadStateFromFile(string filePath)
    {
        if (!IsPoweredOn || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            CpcSaveState state = CpcSaveState.Deserialize(File.ReadAllBytes(filePath));
            _session.RestoreSaveState(state);
            SyncModelAfterStateRestore();
            _lastPresentedVersion = -1;
            DispatchUi(PresentLatestFrameOnUi);
            if (ShowDebugger)
            {
                Debugger.Refresh();
            }

            StatusMessage = _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void SaveStateFile()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Emulator_SaveStateTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            FileName = "cpc-state.cpcstate",
            Filter = "Amstrad CPC Save State (*.cpcstate)|*.cpcstate|All files (*.*)|*.*"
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
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            Filter = "Amstrad CPC Save State (*.cpcstate)|*.cpcstate|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = LoadStateFromFile(dialog.FileName);
        }
    }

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

        if (dialog.ShowDialog() == true && SaveScreenshotToFile(dialog.FileName))
        {
            StatusMessage = _localizationService.Format("Emulator_ScreenshotSavedFormat", Path.GetFileName(dialog.FileName));
        }
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        uint[] pixels = [];
        if (!_session.TryCopyLatestFrame(ref pixels, out int width, out int height))
        {
            return false;
        }

        int pixelCount = width * height;
        if (_frameBlender.PixelCount == pixelCount)
        {
            _frameBlender.Compose(EnableFrameBlending, pixels.AsSpan(0, pixelCount));
        }

        if (PhosphorMode is MonitorPhosphorMode.Amber or MonitorPhosphorMode.Monochrome)
        {
            PngFrameExporter.ApplyPhosphorFilter(pixels.AsSpan(0, pixelCount), PhosphorMode);
        }

        return PngFrameExporter.SaveBgra32(filePath, pixels, width, height);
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
            Title = _localizationService.GetString("Amstrad_Title"),
            InitialDirectory = SampleDirectoryLocator.Resolve("amstrad") ?? string.Empty,
            FileName = string.Create(CultureInfo.InvariantCulture, $"cpc-ay-{DateTime.Now:yyyyMMdd-HHmmss}.wav"),
            Filter = "WAV Audio (*.wav)|*.wav"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = StartWavRecording(dialog.FileName);
        }
    }

    public bool StartWavRecording(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        _session.StartWavRecording(filePath);
        IsRecordingWav = true;
        StatusMessage = _localizationService.Format("Emulator_WavRecordingFormat", Path.GetFileName(filePath));
        return true;
    }

    public string? StopWavRecording()
    {
        string? path = _session.StopWavRecording();
        IsRecordingWav = false;
        if (path is not null)
        {
            StatusMessage = _localizationService.Format("Emulator_WavSavedFormat", Path.GetFileName(path));
        }

        return path;
    }

    public void SendTextInput(string text) => _session.TypeAscii(text);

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
        StatusMessage = ok
            ? Path.GetFileName(filePath)
            : (_session.LastError ?? string.Empty);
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
            : (_session.LastError ?? string.Empty);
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

    public void StepSingleFrameForTest()
    {
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        RefreshPeripheralState();
        UpdateRomBadge();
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
            Name = "CPC-EmulatorLoop",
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
                    StatusMessage = _session.RomSourceDescription;
                }
            });

            long nextFrameTicks = Stopwatch.GetTimestamp();
            double tickFrequency = Stopwatch.Frequency;
            long framePeriodTicks = (long)Math.Round(tickFrequency * CpcEmulatorSession.CyclesPer50HzFrame / CpcMachine.ClockHz);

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
                        StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
                    });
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

            const double nominalFps = 50.0;
            double speedPct = fps / nominalFps * 100.0;
            string modeSuffix = _isUnlimitedSpeedFlag ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"50 Hz • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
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

            if (PhosphorMode is MonitorPhosphorMode.Amber or MonitorPhosphorMode.Monochrome)
            {
                PngFrameExporter.ApplyPhosphorFilter(_presentFrameBuffer.AsSpan(0, pixelCount), PhosphorMode);
            }

            if (_screenBitmap is null || _screenBitmap.PixelWidth != width || _screenBitmap.PixelHeight != height)
            {
                // Amstrad CPC renders 768x272 (Mode 2 horizontal resolution × 272 PAL scanlines).
                // Scale vertical DPI so WPF presents the authentic 4:3 CRT aspect ratio (768x576 DIPs) with zero CPU cost.
                double dpiY = 96.0 * (height * 4.0) / (width * 3.0);
                _screenBitmap = new WriteableBitmap(width, height, 96.0, dpiY, PixelFormats.Bgra32, null);
                ScreenImage = _screenBitmap;
            }

            _screenBitmap.WritePixels(new Int32Rect(0, 0, width, height), _presentFrameBuffer, width * 4, 0);
        }
    }

    private void RefreshPeripheralState()
    {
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
        string badge = settings.AudioMuted
            ? "AY • Muted"
            : string.Create(CultureInfo.InvariantCulture, $"AY • {Math.Clamp(settings.AudioVolumePercent, 0, 100)}%");
        DispatchUi(() => AudioBadgeText = badge);
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
        Debugger.Title = _localizationService.Format("Debugger_Z80TitleFormat", "Amstrad CPC");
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
        _audioPlayer.Dispose();
        StopEmulationThread();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
