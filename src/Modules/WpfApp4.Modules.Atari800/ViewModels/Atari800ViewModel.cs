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
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Modules.Atari800.Behaviors;
using WpfApp4.Modules.Atari800.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Main Atari 800 / 800XL MVVM ViewModel hosting the live ANTIC/GTIA 320x192 display,
/// POKEY 44.1 kHz WinMM audio streaming, SIO .atr disk drive D1:, cartridge slot (.rom/.car),
/// console keys (START/SELECT/OPTION/RESET), joystick ports, and full Phase 1–3 emulator contracts.
/// </summary>
public sealed partial class Atari800ViewModel :
    ViewModelBase,
    IAtariKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorCartridgeController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IDisposable
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly Atari800EmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly DispatcherTimer? _uiPresentTimer;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private CancellationTokenSource? _emuLoopCts;
    private Thread? _emuThread;
    private uint[] _uiFrameBuffer = [];
    private uint[] _presentFrameBuffer = [];
    private readonly FrameBlender _frameBlender = new();
    private WriteableBitmap? _screenBitmap;
    private Atari800SaveState? _quickSaveSlot;
    private long _lastPresentedVersion = -1;
    private long _emuFramesCompleted;
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private volatile bool _isRunningFlag;
    private volatile bool _isUnlimitedSpeedFlag;
    private bool _isSyncingProfile;
    private bool _disposed;

    public Atari800ViewModel(
        Atari800EmulatorSession session,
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
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "Atari800-Audio");

        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        AvailableProfiles = Atari800EmulatorSession.AvailableProfiles;
        AvailableProfileIds = [.. AvailableProfiles.Select(p => p.Id)];
        AvailablePhosphorModes = Enum.GetValues<MonitorPhosphorMode>();
        Controller = new Atari800ControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = new Mos6502DebuggerViewModel(
            title: "Atari 800 · MOS 6502 Debugger",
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
            defaultMemoryAddressHex: "0400");

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId)
            && !string.IsNullOrWhiteSpace(savedProfileId))
        {
            Atari800Profile? savedProfile = AvailableProfiles.FirstOrDefault(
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
        UpdateRomBadge();
        UpdateTelemetryIdle();
        RefreshPeripheralState();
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

    public override string Title
    {
        get
        {
            string localized = _localizationService.GetString("Nav_Atari800");
            return string.Equals(localized, "Nav_Atari800", StringComparison.Ordinal)
                ? "Atari 800 / 800XL"
                : localized;
        }
    }

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public IReadOnlyList<Atari800Profile> AvailableProfiles { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; }

    public string SelectedProfileId => SelectedProfile.Id;

    public string StateFileExtension => ".ataristate";

    public Atari800ControllerViewModel Controller { get; }

    public Mos6502DebuggerViewModel Debugger { get; }

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

    [ObservableProperty]
    public partial bool HasDiskInserted { get; set; }

    [ObservableProperty]
    public partial string MountedDiskName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCartridgeMounted { get; set; }

    [ObservableProperty]
    public partial string MountedCartridgeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Atari800Profile SelectedProfile { get; set; } = Atari800EmulatorSession.AvailableProfiles[0];

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool IsPoweredOn { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; } = true;

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; } = MonitorPhosphorMode.Color;

    [ObservableProperty]
    public partial bool IsRecordingWav { get; set; }

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial bool IsStartPressed { get; set; }

    [ObservableProperty]
    public partial bool IsSelectPressed { get; set; }

    [ObservableProperty]
    public partial bool IsOptionPressed { get; set; }

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = "60 Hz • 0.0 FPS";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = string.Empty;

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

    partial void OnSelectedProfileChanged(Atari800Profile value)
    {
        OnPropertyChanged(nameof(SelectedProfileId));
        if (_isSyncingProfile || value is null)
        {
            return;
        }

        ExecuteWithEmulationRestart(() => _session.Reconfigure(value), updateStatusFromRoms: true);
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

    partial void OnIsStartPressedChanged(bool value) => SyncConsoleButtons();

    partial void OnIsSelectPressedChanged(bool value) => SyncConsoleButtons();

    partial void OnIsOptionPressedChanged(bool value) => SyncConsoleButtons();

    public string CpuArchitecture => "MOS 6502";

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

    [RelayCommand]
    private void ConsoleReset()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        _session.PressSystemReset();
        StatusMessage = "RESET";
    }

    [RelayCommand]
    private void InsertDiskFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Atari800_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("atari800") ?? string.Empty,
            Filter = "Atari ATR Disk Images (*.atr)|*.atr|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDiskFile() => _ = EjectDisk(0);

    [RelayCommand]
    private void InsertCartridgeFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Atari800_CartridgeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("atari800") ?? string.Empty,
            Filter = "Atari Cartridges (*.car;*.rom;*.bin)|*.car;*.rom;*.bin|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeFile() => _ = EjectCartridge();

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
            SyncSelectedProfileFromSession();
            UpdateRomBadge();
            SyncAudioFromSettings(_userSettingsService.Current);
            RefreshPeripheralState();
            _lastPresentedVersion = -1;
            _frameBlender.Reset();
            DispatchUi(PresentLatestFrameOnUi);
            if (ShowDebugger)
            {
                Debugger.Refresh();
            }

            StatusMessage = _localizationService.GetString("Emulator_QuickLoadedStatus");
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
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
            Title = _localizationService.GetString("Atari800_SaveStateTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("atari800") ?? string.Empty,
            FileName = $"{MachineId}-state{StateFileExtension}",
            DefaultExt = StateFileExtension,
            Filter = "Atari 800 Save State (*.ataristate)|*.ataristate|All files (*.*)|*.*"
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
            Title = _localizationService.GetString("Atari800_LoadStateTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("atari800") ?? string.Empty,
            Filter = "Atari 800 Save State (*.ataristate)|*.ataristate|All files (*.*)|*.*"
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
            byte[] bytes = _session.SaveStateToBytes();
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
            StatusMessage = ex.Message;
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
            _session.LoadStateFromBytes(data);
            SyncSelectedProfileFromSession();
            UpdateRomBadge();
            SyncAudioFromSettings(_userSettingsService.Current);
            RefreshPeripheralState();
            _lastPresentedVersion = -1;
            _frameBlender.Reset();
            DispatchUi(PresentLatestFrameOnUi);
            if (ShowDebugger)
            {
                Debugger.Refresh();
            }

            StatusMessage = _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or JsonException or UnauthorizedAccessException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Atari800_ScreenshotTitle"),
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
            Title = _localizationService.GetString("Atari800_WavTitle"),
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

    public void SetKeyCode(byte? keyCode, bool shift = false, bool control = false) =>
        _session.SetKeyCode(keyCode, shift, control);

    public void SetBreak(bool pressed) => _session.SetBreak(pressed);

    public string MachineId => "atari800";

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

    public bool IsCartridgeInserted => HasCartridgeMounted;

    public EmulatorRuntimeStatus GetStatus() => new(
        MachineId,
        SelectedProfile.DisplayName,
        IsRunning,
        _session.MountedDiskPath,
        null,
        null,
        Atari800EmulatorSession.ReadScreenText(),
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
        else if (!string.IsNullOrWhiteSpace(_session.LastError))
        {
            StatusMessage = _session.LastError;
        }

        return ok;
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        bool ok = _session.EjectDisk(driveIndex);
        RefreshPeripheralState();
        return ok;
    }

    public bool InsertCartridge(string filePath)
    {
        bool ok = _session.InsertCartridge(filePath);
        RefreshPeripheralState();
        if (ok)
        {
            StatusMessage = Path.GetFileName(filePath);
        }
        else if (!string.IsNullOrWhiteSpace(_session.LastError))
        {
            StatusMessage = _session.LastError;
        }

        return ok;
    }

    public bool EjectCartridge()
    {
        bool ok = _session.EjectCartridge();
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

        _session.TypeAscii(text);
        return true;
    }

    public bool Reset()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        _frameBlender.Reset();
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
            StatusMessage = ex.Message;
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
            StatusMessage = ex.Message;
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

        Atari800Profile? match = AvailableProfiles.FirstOrDefault(
            p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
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
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
        DispatchUi(PresentLatestFrameOnUi);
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
        UpdateTelemetryIdle();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        if (updateStatusFromRoms)
        {
            StatusMessage = _session.HasValidRoms ? string.Empty : _session.RomSourceDescription;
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
            Name = "Atari800-EmulatorLoop",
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

            Atari800Profile profile = _session.SelectedProfile;
            long nextFrameTicks = Stopwatch.GetTimestamp();
            double tickFrequency = Stopwatch.Frequency;
            long framePeriodTicks = (long)Math.Round(tickFrequency * profile.CyclesPerFrame / (double)profile.ClockHz);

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

            Atari800Profile profile = _session.SelectedProfile;
            double nominalFps = profile.NominalFps;
            double speedPct = fps / nominalFps * 100.0;
            string tvStd = profile.IsPal ? "50 Hz" : "60 Hz";
            string modeSuffix = _isUnlimitedSpeedFlag ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"{tvStd} • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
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
                double dpiY = 96.0 * (height * 4.0) / (width * 3.0);
                _screenBitmap = new WriteableBitmap(width, height, 96.0, dpiY, PixelFormats.Bgra32, null);
                ScreenImage = _screenBitmap;
            }

            _screenBitmap.WritePixels(new Int32Rect(0, 0, width, height), _presentFrameBuffer, width * 4, 0);
        }
    }

    private void RefreshPeripheralState()
    {
        HasDiskInserted = !string.IsNullOrWhiteSpace(_session.MountedDiskPath);
        MountedDiskName = HasDiskInserted
            ? Path.GetFileName(_session.MountedDiskPath!)
            : _localizationService.GetString("Emulator_NoDiskInserted");

        HasCartridgeMounted = !string.IsNullOrWhiteSpace(_session.MountedCartridgePath);
        MountedCartridgeName = HasCartridgeMounted
            ? Path.GetFileName(_session.MountedCartridgePath!)
            : _localizationService.GetString("Emulator_NoCartridge");
    }

    private void SyncConsoleButtons() =>
        _session.SetConsoleButtons(IsOptionPressed, IsSelectPressed, IsStartPressed);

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

    private void UpdateRomBadge()
    {
        RomBadgeText = $"ROM: {_session.RomSourceDescription}";
    }

    private void UpdateTelemetryIdle()
    {
        string tvStd = _session.SelectedProfile.IsPal ? "50 Hz" : "60 Hz";
        TelemetryText = $"{tvStd} • 0.0 FPS";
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
            ? _localizationService.GetString("Atari800_AudioBadgeMuted")
            : _localizationService.Format("Atari800_AudioBadgeFormat", Math.Clamp(settings.AudioVolumePercent, 0, 100));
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
