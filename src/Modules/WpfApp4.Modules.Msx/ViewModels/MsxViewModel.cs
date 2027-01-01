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
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Msx;
using WpfApp4.Modules.Msx.Behaviors;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Msx;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Main MSX1 MVVM ViewModel hosting the live TMS9918A display (60 Hz NTSC background thread),
/// AY-3-8910 WinMM audio streaming, 3.5" MSX-DOS floppy drive &amp; cartridge slot controls,
/// and <see cref="IEmulatorRuntimeController"/> automation hooks.
/// </summary>
public sealed partial class MsxViewModel :
    ProfileConfiguredMachineViewModel,
    IMsxKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorCartridgeController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IEmulatorExpansionController,
    IEmulatorCopyExpansions,
    IEmulatorPrinterController,
    IEmulatorPrinterNotifications,
    IPrinterExpansionHost,
    IEmulatorPortsController
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly MsxEmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly ExpansionSet<MsxViewModel> _expansions;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly PrintoutPreviewViewModel _printout;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private int _debuggerRefreshDivider;
    private bool _isSyncingBiosProfile;

    internal static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    public PrinterPanelViewModel? PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;

    public MsxViewModel(
        MsxEmulatorSession session,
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
        _expansions = new(this, MsxExpansions.All, localizationService, () => OnPropertyChanged(nameof(Expansions)));
        _printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localizationService, PrinterExpansionChoices,
            SetPrinterPanelSelection, "MsxPrinter", "Msx", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        InitializeDisplayOptions(false, MonitorPhosphorMode.Color);
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "MSX-AyAudio");

        AvailableSpeedModes = [SpeedRealtime, SpeedUnlimited];
        AvailableBiosProfiles = MsxEmulatorSession.AvailableBiosProfiles;
        AvailableProfileIds = [.. AvailableBiosProfiles.Select(p => p.Id)];
        AvailablePhosphorModes = Enum.GetValues<MonitorPhosphorMode>();
        Controller = new MsxControllerViewModel(_session, _userSettingsService, _localizationService, gamepadInputService);
        Debugger = CreateCpuMonitor(
            title: DebuggerTitle(),
            localizationService: _localizationService,
            defaultMemoryAddressHex: "C000",
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrameFromDebugger,
            isAvailable: () => IsPoweredOn && _session.EnsureInitialized(),
            isRunning: () => IsRunning,
            toggleRunPause: () => ToggleRunPauseCommand.Execute(null));
        EjectCartridgeCommand = new RelayCommand(() => _ = EjectCartridge());

        if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId)
            && !string.IsNullOrWhiteSpace(savedProfileId))
        {
            MsxBiosProfile? savedProfile = AvailableBiosProfiles.FirstOrDefault(
                p => string.Equals(p.Id, savedProfileId, StringComparison.OrdinalIgnoreCase));
            if (savedProfile is not null && !Equals(savedProfile, _session.SelectedBiosProfile))
            {
                _session.Reconfigure(savedProfile);
            }
        }

        _isSyncingBiosProfile = true;
        SelectedBiosProfile = _session.SelectedBiosProfile;
        _isSyncingBiosProfile = false;

        HasFloppyController = _session.HasFloppyController;
        SelectedSpeedMode = SpeedRealtime;
        UpdateRomBadge();
        RefreshPeripheralState();
        SyncAudioFromSettings(_userSettingsService.Current);

        _userSettingsService.SettingsChanged += OnUserSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    protected override string ConfigurationMachineId => MachineId;
    protected override IReadOnlyList<FixedMachineProfile> ConfigurationProfiles => [.. AvailableBiosProfiles.Select(p => new FixedMachineProfile(
        p.Id, p.DisplayName, RomFiles: MsxRomFiles(p)))];

    private static List<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> MsxRomFiles(MsxBiosProfile profile)
    {
        List<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> files =
            [new("bios", profile.Id == "cbios" ? ["msx/cbios_msx1_br.rom", "msx/cbios_main_msx1_br.rom"] : [$"msx/{profile.BiosFileName}"])];
        if (profile.DiskRomFileName is { } disk) files.Add(new("disk", [$"msx/{disk}"]));
        if (profile.Id == "cbios-msx2")
        {
            files.Add(new("logo", ["msx/cbios_logo_msx2.rom"]));
            files.Add(new("sub", ["msx/cbios_sub.rom"]));
        }
        return files;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString(MachineId == "msx2" ? "Msx2_Title" : "Msx_Title");

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts => MachineId == "msx2"
        ? [
            new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "14-pin Centronics Printer"),
            new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 MSX Joystick Port 1", IsHotPlugSupported: true),
            new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 MSX Joystick Port 2", IsHotPlugSupported: true),
            new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "8-pin DIN Cassette Interface"),
            new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "3.5\" MSX-DOS Floppy Drive"),
            new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "SCART RGB / Composite + PSG / Audio")
          ]
        : [
            new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "14-pin Centronics Printer"),
            new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 MSX Joystick Port 1", IsHotPlugSupported: true),
            new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 MSX Joystick Port 2", IsHotPlugSupported: true),
            new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "8-pin DIN Cassette Interface"),
            new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "Composite / RF Video + AY-3-8910 Audio")
          ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("slot1", "Cartridge Slot 1", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "50-pin MSX Cartridge Slot 1"),
        new("slot2", "Cartridge Slot 2", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "50-pin MSX Cartridge Slot 2")
    ];

    public IReadOnlyList<string> AvailableSpeedModes { get; }

    public IReadOnlyList<MsxBiosProfile> AvailableBiosProfiles { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public PrintoutPreviewViewModel Printout => _printout;

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;

    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout() => _session.ClearPrintout();

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; }

    public string SelectedProfileId => SelectedBiosProfile.Id;

    public MsxControllerViewModel Controller { get; }

    public CpuMonitorViewModel Debugger { get; }

    public IRelayCommand EjectCartridgeCommand { get; }

    [ObservableProperty]
    public partial MsxBiosProfile SelectedBiosProfile { get; set; } = MsxEmulatorSession.AvailableBiosProfiles[0];

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial bool HasFloppyController { get; set; }

    [ObservableProperty]
    public partial string MountedDiskName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDiskInserted { get; set; }

    [ObservableProperty]
    public partial string MountedCartridgeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCartridgeLoaded { get; set; }

    [ObservableProperty]
    public partial bool HasTapeLoaded { get; set; }

    [ObservableProperty]
    public partial bool IsTapePlaying { get; set; }

    public string? LoadedTapePath => _session.LoadedTapePath;

    public string StateFileExtension => ".msxstate";

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = "60 Hz • 0.0 FPS";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = "AY • 80%";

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

    partial void OnSelectedBiosProfileChanged(MsxBiosProfile value)
    {
        OnPropertyChanged(nameof(SelectedProfileId));
        if (_isSyncingBiosProfile || value is null)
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

    protected override IMachineDebugSession? DebugSession => _session;

    protected override void RefreshDebugger() => Debugger.Refresh();

    public string CpuArchitecture => "Zilog Z80";

    public void StepInstruction()
    {
        if (!IsPoweredOn || !_session.EnsureInitialized())
        {
            return;
        }

        _session.StepInstruction();
        DispatchUi(PresentFrame);
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    private void StepSingleFrameFromDebugger()
    {
        if (!IsPoweredOn || !_session.EnsureInitialized())
        {
            return;
        }

        _ = _session.StepAndPublishFrame();
        HasFloppyController = _session.HasFloppyController;
        RefreshPeripheralState();
        UpdateRomBadge();
        DispatchUi(PresentFrame);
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
        HasFloppyController = _session.HasFloppyController;
        UpdateRomBadge();
        RefreshPeripheralState();
        if (updateStatusFromRoms)
        {
            StatusMessage = _session.HasValidRoms ? string.Empty : _session.RomSourceDescription;
        }

        DispatchUi(PresentFrame);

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
            Title = _localizationService.GetString("Msx_DiskBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("msx") ?? string.Empty,
            Filter = "MSX Disk Images (*.dsk;*.img)|*.dsk;*.img|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDisk() => _ = EjectDisk(0);

    [RelayCommand]
    private void LoadCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Msx_CartridgeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("msx") ?? string.Empty,
            Filter = "MSX Cartridge ROMs (*.rom)|*.rom|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = LoadCartridge(dialog.FileName);
        }
    }

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    // Every operation needs the session initialized, and it is asked after the checks that come before it.
    protected override bool CanUseState(StateOperation operation, string? filePath) =>
        base.CanUseState(operation, filePath) && _session.EnsureInitialized();

    protected override object CaptureQuickState() => _session.CaptureSaveState();

    protected override void RestoreQuickState(object state) => _session.RestoreSaveState((MsxSaveState)state);

    protected override byte[] SerializeState(string filePath) => _session.CaptureSaveState().Serialize();

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.RestoreSaveState(MsxSaveState.Deserialize(data));

    protected override bool CreatesStateFolder => true;

    protected override void AfterStateRestored()
    {
        _isSyncingBiosProfile = true;
        SelectedBiosProfile = _session.SelectedBiosProfile;
        _isSyncingBiosProfile = false;
        SyncConfigurationProfile();
        HasFloppyController = _session.HasFloppyController;
        UpdateRomBadge();
        RefreshPeripheralState();
        InvalidateFrame();
        DispatchUi(PresentFrame);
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
            StateOperation.SaveFile => exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException,
            StateOperation.LoadFile => exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException,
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
            ? (_localizationService.GetString("Emulator_SaveStateTitle"), "msx-state.msxstate", SampleDirectoryLocator.Resolve("msx") ?? string.Empty, "MSX Save State (*.msxstate)|*.msxstate|All files (*.*)|*.*", string.Empty)
            : (_localizationService.GetString("Emulator_LoadStateTitle"), string.Empty, SampleDirectoryLocator.Resolve("msx") ?? string.Empty, "MSX Save State (*.msxstate)|*.msxstate|All files (*.*)|*.*", string.Empty);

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

        if (FileDialogs.Show(dialog))
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    protected override IWavRecordingSession? WavSession => _session;

    protected override (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => (
        "Record Audio (WAV)",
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

    public string MachineId => MsxModule.ModuleId;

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

    public bool IsCartridgeInserted => HasCartridgeLoaded;

    public bool InsertCartridge(string filePath) => LoadCartridge(filePath);

    public EmulatorRuntimeStatus GetStatus() => new(
        MachineId,
        MsxModel.DisplayName,
        IsRunning,
        _session.MountedDiskPath,
        _session.LoadedTapePath ?? _session.MountedCartridgePath,
        _session.HasTapeLoaded
            ? (_session.IsTapePlaying ? "Playing" : "Stopped")
            : (HasCartridgeLoaded ? "Cartridge" : "Empty"),
        _session.ReadScreenText(),
        IsPoweredOn);

    protected override void OnPoweringOn()
    {
        DiscardScreen();

        _session.Reset();
        HasFloppyController = _session.HasFloppyController;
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
        HasFloppyController = _session.HasFloppyController;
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

    public bool LoadCartridge(string filePath)
    {
        bool ok = _session.LoadCartridge(filePath);
        HasFloppyController = _session.HasFloppyController;
        RefreshPeripheralState();
        StatusMessage = ok
            ? Path.GetFileName(filePath)
            : (_session.LastError ?? string.Empty);
        return ok;
    }

    public bool EjectCartridge()
    {
        bool ok = _session.EjectCartridge();
        RefreshPeripheralState();
        StatusMessage = string.Empty;
        return ok;
    }

    public bool LoadTape(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        int mapperIdx = filePath.IndexOf("?mapper=", StringComparison.OrdinalIgnoreCase);
        string actualPath = mapperIdx >= 0 ? filePath[..mapperIdx] : filePath;
        if (actualPath.EndsWith(".rom", StringComparison.OrdinalIgnoreCase))
        {
            return LoadCartridge(filePath);
        }

        if (!actualPath.EndsWith(".cas", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool ok = _session.LoadTape(actualPath);
        RefreshPeripheralState();
        StatusMessage = ok
            ? Path.GetFileName(actualPath)
            : MediaInUseException.Describe(_session.LastError, actualPath, _localizationService);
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

        MsxBiosProfile? match = FindProfile(AvailableBiosProfiles, profileId, p => p.Id);
        if (match is null)
        {
            return false;
        }

        if (!Equals(SelectedBiosProfile, match))
        {
            SelectedBiosProfile = match;
        }

        return true;
    }

    public void StepSingleFrameForTest()
    {
        _ = _session.EnsureInitialized();
        _ = _session.StepAndPublishFrame();
        HasFloppyController = _session.HasFloppyController;
        RefreshPeripheralState();
        UpdateRomBadge();
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            Debugger.Refresh();
        }
    }

    protected override string LoopThreadName => "MSX-EmulatorLoop";

    protected override double FramePeriodSeconds => (double)MsxEmulatorSession.CyclesPer60HzFrame / MsxModel.ClockHz;

    protected override bool CanStepFrame => _session.IsInitialized;

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override bool PrepareLoop(CancellationToken cancellationToken)
    {
        bool initialized = _session.EnsureInitialized();
        DispatchUi(() =>
        {
            HasFloppyController = _session.HasFloppyController;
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

            const double nominalFps = 60.0;
            double speedPct = fps / nominalFps * 100.0;
            string modeSuffix = IsUnlimited ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"60 Hz • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    // TMS9918A renders 280x240 (256x192 active area + borders), shown with the 4:3 CRT aspect ratio.
    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height) =>
        _session.TryCopyPublishedFrame(ref version, ref destination, out width, out height);

    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height) =>
        _session.TryCopyLatestFrameForCapture(out pixels, out width, out height);

    private void RefreshPeripheralState()
    {
        (bool hasDisk, string? diskName) = _session.WithFloppyDrive(drive =>
            drive is null ? (false, (string?)null) : (drive.HasDisk, drive.ImageName));

        HasDiskInserted = hasDisk;
        MountedDiskName = hasDisk && !string.IsNullOrWhiteSpace(diskName)
            ? diskName
            : _localizationService.GetString("Msx_NoDiskInserted");

        (bool hasCart, string? cartName) = _session.WithCartridge(cart =>
            cart is null ? (false, (string?)null) : (true, cart.Name));

        HasCartridgeLoaded = hasCart;
        MountedCartridgeName = hasCart && !string.IsNullOrWhiteSpace(cartName)
            ? cartName
            : _localizationService.GetString("Msx_NoCartridgeLoaded");

        HasTapeLoaded = _session.HasTapeLoaded;
        IsTapePlaying = _session.IsTapePlaying;
        OnPropertyChanged(nameof(LoadedTapePath));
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

    private string DebuggerTitle() => _localizationService.Format("Debugger_Z80TitleFormat", MachineId == "msx2" ? "MSX2" : "MSX1");

    private bool SetPrinter(string profileId, bool attached)
    {
        bool success = attached
            ? _session.SetPrinter(profileId)
            : PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);
        NotifyPrinterProperties();
        return success;
    }

    bool IPrinterExpansionHost.SetPrinter(string profileId, bool attached) => SetPrinter(profileId, attached);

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

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        IsRecordingWav = false;
        _session.PrinterChanged -= OnSessionPrinterChanged;
        PrinterPanel?.Dispose();
        _audioPlayer.Dispose();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
