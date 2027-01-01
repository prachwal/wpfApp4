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
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Main Atari 800 / 800XL MVVM ViewModel hosting the live ANTIC/GTIA 320x192 display,
/// POKEY 44.1 kHz WinMM audio streaming, SIO .atr disk drive D1:, cartridge slot (.rom/.car),
/// console keys (START/SELECT/OPTION/RESET), joystick ports, and full Phase 1–3 emulator contracts.
/// </summary>
public sealed partial class Atari800ViewModel :
    ProfileConfiguredMachineViewModel,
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
    IEmulatorCopyExpansions,
    IEmulatorFujiNetStatus,
    IEmulatorStateRefusal,
    IEmulatorPrinterController,
    IEmulatorPrinterNotifications,
    IEmulatorVideoConnection,
    IEmulatorPortsController
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    // Per copy like the ZX expansions: the shared machine-setting map, keyed by the setting name.
    private const string VideoConnectionSettingKey = "atari800.video";

    /// <summary>One choice of the video connection; <see cref="Option"/> is the enum name lower-cased, as MCP shows it.</summary>
    public sealed record VideoConnectionChoice(AtariVideoConnection Connection, string Option, string Label);

    private readonly Atari800EmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly PrintoutPreviewViewModel _printout;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private double _loopFramePeriodSeconds;
    private bool _isSyncingProfile;
    private CancellationToken _loopToken;
    private static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(PrinterTransport.Sio).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    public PrinterPanelViewModel PrinterPanel { get; }
    public event EventHandler? PrinterChanged;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("sio", "SIO", MachinePortKind.Sio, MachinePortGroup.SerialParallel, "13-pin Atari SIO Bus (Disk / Cassette / Printer)"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Controller Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Controller Port 2", IsHotPlugSupported: true),
        new("joy3", "Joy 3", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Controller Port 3 (400/800)", IsHotPlugSupported: true),
        new("joy4", "Joy 4", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Controller Port 4 (400/800)", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "5-pin DIN (Composite / S-Video) + RF / POKEY Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("slot1", "Cartridge Slot 1", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "Left Cartridge Slot (.rom / .car)"),
        new("slot2", "Cartridge Slot 2", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "Right Cartridge Slot (Atari 800)")
    ];

    public Atari800ViewModel(
        Atari800EmulatorSession session,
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
            SetPrinterPanelSelection, "AtariPrinter", "Atari", titleKey: "Emulator_PrinterSioTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        InitializeDisplayOptions(true, MonitorPhosphorMode.Color);
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "Atari800-Audio");

        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        AvailableProfiles = Atari800EmulatorSession.AvailableProfiles;
        AvailableProfileIds = [.. AvailableProfiles.Select(p => p.Id)];
        AvailablePhosphorModes = Enum.GetValues<MonitorPhosphorMode>();
        AvailableVideoConnections = [.. Enum.GetValues<AtariVideoConnection>().Select(connection => new VideoConnectionChoice(
            connection, connection.ToString().ToLowerInvariant(), _localizationService.GetString($"Atari800_Video{connection}")))];
        VideoConnectionOptions = [.. AvailableVideoConnections.Select(c => c.Option)];
        Controller = new Atari800ControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = CreateCpuMonitor(
            title: DebuggerTitle(),
            localizationService: _localizationService,
            defaultMemoryAddressHex: "0400",
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrameFromDebugger,
            isAvailable: () => IsPoweredOn && _session.EnsureInitialized(),
            isRunning: () => IsRunning,
            toggleRunPause: () => ToggleRunPauseCommand.Execute(null));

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

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(VideoConnectionSettingKey, out string? savedVideo)
            && AvailableVideoConnections.FirstOrDefault(c => string.Equals(c.Option, savedVideo, StringComparison.OrdinalIgnoreCase)) is { } savedChoice)
        {
            _session.SetVideoConnection(savedChoice.Connection);
        }
        // Set before the property is first read, so the change handler sees the same value and writes nothing.
        SelectedVideoConnection = AvailableVideoConnections.First(c => c.Connection == _session.VideoConnection);

        _userSettingsService.SettingsChanged += OnUserSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    protected override string ConfigurationMachineId => MachineId;
    protected override IReadOnlyList<FixedMachineProfile> ConfigurationProfiles => [.. AvailableProfiles.Select(p => new FixedMachineProfile(
        p.Id, p.DisplayName, p.RamKb, p.ClockHz, p.IsXl
            ? [new("os", [.. p.OsRomFileNames.Select(f => $"atari800/{f}")]), new("basic", [.. p.BasicRomFileNames.Select(f => $"atari800/{f}")])]
            : [new("os", [.. p.OsRomFileNames.Select(f => $"atari800/{f}")])]))];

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

    public IReadOnlyList<VideoConnectionChoice> AvailableVideoConnections { get; }

    public IReadOnlyList<string> VideoConnectionOptions { get; }

    [ObservableProperty]
    public partial VideoConnectionChoice? SelectedVideoConnection { get; set; }

    public string VideoConnection => _session.VideoConnection.ToString().ToLowerInvariant();

    partial void OnSelectedVideoConnectionChanged(VideoConnectionChoice? value)
    {
        if (value is null || value.Connection == _session.VideoConnection) return;
        _session.SetVideoConnection(value.Connection);
        PersistVideoConnection(value.Option);
    }

    public bool SetVideoConnection(string value)
    {
        VideoConnectionChoice? choice = AvailableVideoConnections
            .FirstOrDefault(c => string.Equals(c.Option, value, StringComparison.OrdinalIgnoreCase));
        if (choice is null) return false;
        SelectedVideoConnection = choice;
        return true;
    }

    private void PersistVideoConnection(string option)
    {
        _ = _userSettingsService.UpdateAsync(settings =>
        {
            Dictionary<string, string> profiles = new(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [VideoConnectionSettingKey] = option
            };
            return settings with { MachineProfiles = profiles };
        });
    }

    public string SelectedProfileId => SelectedProfile.Id;

    public string StateFileExtension => ".ataristate";

    public Atari800ControllerViewModel Controller { get; }

    public CpuMonitorViewModel Debugger { get; }

    [ObservableProperty]
    public partial int FujiNetPort { get; set; } = 9997;

    public bool IsFujiNetAttached
    {
        get => _session.FujiNetAttached;
        set => SetExpansionAttached("fujinet", value);
    }

    public string FujiNetConnectionStatus => _localizationService.GetString(_session.FujiNetConnected
        ? "Atari800_FujiNetConnected" : "Atari800_FujiNetListening");
    public FujiNetStatus? FujiNetStatus => _session.FujiNetStatus;
    public string FujiNetDetails => FujiNetStatus is { } status
        ? _localizationService.Format("Atari800_FujiNetDetails", status.LastFrame ?? "—", status.Timeouts)
        : string.Empty;
    public IReadOnlyList<string> CopyExpansionIds => ["fujinet", .. PrinterExpansionViewModel.CopyExpansionIds(PrinterExpansionChoices)];
    public IReadOnlyList<EmulatorExpansion> Expansions => [new("fujinet", "FujiNet", true, IsFujiNetAttached, null), ..
        PrinterExpansionViewModel.CreateExpansions(PrinterExpansionChoices, true, PrinterStatus?.ProfileId)];

    public PrintoutPreviewViewModel Printout => _printout;
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public byte[] RawPrintout() => _session.RawPrintout();

    public bool SetExpansionAttached(string id, bool attached)
    {
        if (PrinterExpansionChoices.Any(choice => string.Equals($"printer-{choice.Id}", id, StringComparison.OrdinalIgnoreCase)))
        {
            string? profileId = attached ? id["printer-".Length..] : null;
            bool selected = _session.SetPrinter(profileId);
            NotifyPrinterProperties();
            return selected;
        }
        if (!string.Equals(id, "fujinet", StringComparison.OrdinalIgnoreCase)) return false;
        if (attached && (FujiNetPort is < 1 or > 65535)) return false;
        bool success = true;
        string? error = null;
        ExecuteWithEmulationRestart(() =>
        {
            try { _session.SetFujiNet(attached, FujiNetPort); }
            catch (System.Net.Sockets.SocketException ex) { success = false; error = ex.Message; }
        });
        if (error is not null) StatusMessage = error;
        OnPropertyChanged(nameof(IsFujiNetAttached));
        OnPropertyChanged(nameof(FujiNetConnectionStatus));
        OnPropertyChanged(nameof(FujiNetDetails));
        OnPropertyChanged(nameof(Expansions));
        PrinterPanel.Refresh();
        return success;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId) ? PrinterStatus is null || _session.SetPrinter(null) : _session.SetPrinter(profileId);
        NotifyPrinterProperties();
        return success;
    }

    private void NotifyPrinterProperties()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        PrinterPanel.Refresh();
        Printout.Refresh();
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        Printout.Refresh();
    }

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
        base.OnNavigatedTo();
    }

    partial void OnSelectedSpeedModeChanged(string value)
    {
        bool unlimited = string.Equals(value, SpeedUnlimited, StringComparison.OrdinalIgnoreCase);
        IsUnlimited = unlimited;
        SetAudioPaused(!IsRunRequested || unlimited);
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

    protected override void OnDebuggerVisibilityChanged()
    {
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    partial void OnIsStartPressedChanged(bool value) => SyncConsoleButtons();

    partial void OnIsSelectPressedChanged(bool value) => SyncConsoleButtons();

    partial void OnIsOptionPressedChanged(bool value) => SyncConsoleButtons();

    protected override IMachineDebugSession? DebugSession => _session;

    protected override void RefreshDebugger() => Debugger.Refresh();

    public string CpuArchitecture => "MOS 6502";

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

    [RelayCommand]
    private void ConsoleReset()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        _session.PressSystemReset();
        StatusMessage = _localizationService.GetString("Atari800_SystemResetStatus");
    }

    [RelayCommand]
    private void InsertDiskFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Atari800_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("atari800") ?? string.Empty,
            Filter = "Atari Disk Images (*.atr;*.xfd)|*.atr;*.xfd|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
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

        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeFile() => _ = EjectCartridge();

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    // A save needs the session initialized; a load only needs the power, as the old code did.
    protected override bool CanUseState(StateOperation operation, string? filePath)
    {
        LastStateRefusal = null;
        if (!base.CanUseState(operation, filePath))
        {
            return false;
        }

        // The connection to FujiNet-PC cannot be part of a snapshot.
        if (_session.FujiNetAttached)
        {
            LastStateRefusal = _localizationService.GetString("Atari800_FujiNetStateUnavailable");
            StatusMessage = LastStateRefusal;
            return false;
        }

        return operation is not (StateOperation.QuickSave or StateOperation.SaveFile) || _session.EnsureInitialized();
    }

    public string? LastStateRefusal { get; private set; }

    protected override object CaptureQuickState() => _session.CaptureSaveState();

    protected override void RestoreQuickState(object state) => _session.RestoreSaveState((Atari800SaveState)state);

    protected override byte[] SerializeState(string filePath) => _session.SaveStateToBytes();

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.LoadStateFromBytes(data);

    protected override bool CreatesStateFolder => true;

    protected override void AfterStateRestored()
    {
        SyncSelectedProfileFromSession();
        SyncConfigurationProfile();
        UpdateRomBadge();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        ResetFrameHistory();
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
            ? (_localizationService.GetString("Atari800_SaveStateTitle"), $"{MachineId}-state{StateFileExtension}", SampleDirectoryLocator.Resolve("atari800") ?? string.Empty, "Atari 800 Save State (*.ataristate)|*.ataristate|All files (*.*)|*.*", StateFileExtension)
            : (_localizationService.GetString("Atari800_LoadStateTitle"), string.Empty, SampleDirectoryLocator.Resolve("atari800") ?? string.Empty, "Atari 800 Save State (*.ataristate)|*.ataristate|All files (*.*)|*.*", string.Empty);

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

        if (FileDialogs.Show(dialog))
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    protected override IWavRecordingSession? WavSession => _session;

    protected override (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => (
        _localizationService.GetString("Atari800_WavTitle"),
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
        _session.MountedTapePath,
        _session.TapeState,
        Atari800EmulatorSession.ReadScreenText(),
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

    public bool LoadTape(string filePath)
    {
        bool ok = _session.LoadTape(filePath);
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

    public bool TapeControl(string action)
    {
        bool ok = _session.TapeControl(action);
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

        ResetFrameHistory();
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

        Atari800Profile? match = FindProfile(AvailableProfiles, profileId, p => p.Id);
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
        DispatchUi(PresentFrame);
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
        UpdateTelemetryIdle();
        SyncAudioFromSettings(_userSettingsService.Current);
        RefreshPeripheralState();
        if (updateStatusFromRoms)
        {
            StatusMessage = _session.HasValidRoms ? string.Empty : _session.RomSourceDescription;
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

    protected override string LoopThreadName => "Atari800-EmulatorLoop";

    protected override double FramePeriodSeconds => _loopFramePeriodSeconds;

    protected override bool CanStepFrame => _session.IsInitialized;

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override bool PrepareLoop(CancellationToken cancellationToken)
    {
        _loopToken = cancellationToken;
        bool initialized = _session.EnsureInitialized();
        DispatchUi(() =>
        {
            UpdateRomBadge();
            if (!initialized)
            {
                StatusMessage = _session.RomSourceDescription;
            }
        });

        // Read once per loop start, as the old loop did: a state load can switch the profile while the loop runs.
        Atari800Profile profile = _session.SelectedProfile;
        _loopFramePeriodSeconds = profile.CyclesPerFrame / (double)profile.ClockHz;
        return true;
    }

    protected override bool StepLoopFrame()
    {
        bool hitBreakpoint = _session.StepAndPublishFrame(_loopToken);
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

        if (IsRunning)
        {
            _ = _session.TryWhileIdle(Controller.PollAndApply);
        }

        PresentFrame();
        RefreshPeripheralState();
        if (IsFujiNetAttached)
        {
            OnPropertyChanged(nameof(FujiNetConnectionStatus));
            OnPropertyChanged(nameof(FujiNetDetails));
        }
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            _ = _session.TryWhileIdle(Debugger.Refresh);
        }

        if (_fpsWatch.ElapsedMilliseconds >= 500)
        {
            long currentFrames = FramesCompleted;
            double fps = (currentFrames - _lastFpsFrameCount) / _fpsWatch.Elapsed.TotalSeconds;
            _lastFpsFrameCount = currentFrames;
            _fpsWatch.Restart();

            Atari800Profile profile = _session.SelectedProfile;
            double nominalFps = profile.NominalFps;
            double speedPct = fps / nominalFps * 100.0;
            string tvStd = profile.IsPal ? "50 Hz" : "60 Hz";
            string modeSuffix = IsUnlimited ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"{tvStd} • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height) =>
        _session.TryCopyPublishedFrame(ref version, ref destination, out width, out height);

    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height) =>
        _session.TryCopyLatestFrameForCapture(out pixels, out width, out height);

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
        Debugger.Title = DebuggerTitle();
        RefreshPeripheralState();
    }

    private string DebuggerTitle() => _localizationService.Format("Debugger_6502TitleFormat", "Atari 800");

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        IsRecordingWav = false;
        _audioPlayer.Dispose();
        _session.PrinterChanged -= OnSessionPrinterChanged;
        PrinterPanel.Dispose();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
