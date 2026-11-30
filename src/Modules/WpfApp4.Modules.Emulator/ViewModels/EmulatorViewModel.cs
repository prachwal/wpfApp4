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
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Modules.Emulator.Behaviors;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;
using WpfApp4.ViewModels.Emulator;

namespace WpfApp4.ViewModels;

public enum EmulatorSpeedMode
{
    Realtime100 = 0,
    Unlimited = 1
}

public sealed record SpeedModeOption(EmulatorSpeedMode Mode, string Label);

/// <summary>
/// Main Commodore 64 Emulator MVVM ViewModel hosting the live VIC-II screen (rendered from a dedicated
/// background emulation thread), an instant retro splash screen during async KERNAL boot, and dedicated
/// hardware control panels (Drive 1541, Datassette 1530, Cartridge Slot, Mapped Controller).
/// </summary>
public sealed partial class EmulatorViewModel :
    ViewModelBase,
    IEmulatorKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorSerialHost,
    ISerialInterfaceSelector,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorCartridgeController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorStateRefusal,
    IEmulatorDebuggerController,
    IDisposable
{
    private const int BootFrameCount = 145;

    private readonly C64EmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmAudioStreamPlayer _audioPlayer;
    private readonly DispatcherTimer? _uiPresentTimer;
    private CancellationTokenSource? _emuLoopCts;
    private Thread? _emuThread;
    private uint[] _uiFrameBuffer = [];
    private uint[] _presentFrameBuffer = [];
    private readonly FrameBlender _frameBlender = new();
    private WriteableBitmap? _screenBitmap;
    private long _lastPresentedVersion;
    private long _emuFramesCompleted;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private volatile bool _isRunningFlag;
    private volatile bool _isUnlimitedSpeedFlag;
    private volatile bool _hasBootedOnce;
    private C64SaveState? _quickSaveSlot;
    private string? _stateRefusal;
    private int _debuggerRefreshDivider;
    private bool _isSyncing;
    private bool _disposed;

    /// <summary>The MachineProfiles key of the serial interface the user chose; it is restored at the next start.</summary>
    private const string SerialInterfaceSettingKey = "c64.serial-interface";

    /// <summary>The serial interfaces the C64 offers: MCP id, the interface, and the resource key of its name.</summary>
    private static readonly (string Id, C64SerialInterface Value, string NameKey)[] SerialInterfaceChoices =
    [
        ("none", C64SerialInterface.None, "Serial_Interface_None"),
        ("userport", C64SerialInterface.UserPort, "Serial_Interface_UserPort"),
        ("up9600", C64SerialInterface.Up9600, "Serial_Interface_Up9600"),
        ("swiftlink-de", C64SerialInterface.SwiftLinkDe, "Serial_Interface_SwiftLinkDe"),
        ("swiftlink-df", C64SerialInterface.SwiftLinkDf, "Serial_Interface_SwiftLinkDf"),
        ("turbo232-de", C64SerialInterface.Turbo232De, "Serial_Interface_Turbo232De"),
        ("turbo232-df", C64SerialInterface.Turbo232Df, "Serial_Interface_Turbo232Df"),
    ];

    /// <summary>Resource key of each serial interface id's name, for the serial port panel.</summary>
    public static IReadOnlyDictionary<string, string> SerialInterfaceNameKeys { get; } =
        SerialInterfaceChoices.ToDictionary(choice => choice.Id, choice => choice.NameKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>The serial interface saved by the user, or null when none is saved or its id is unknown.</summary>
    private C64SerialInterface? SavedSerialInterface() =>
        _userSettingsService.Current.MachineProfiles.TryGetValue(SerialInterfaceSettingKey, out string? id)
        && SerialInterfaceChoices.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) is { Id: not null } choice
            ? choice.Value
            : null;

    /// <summary>The serial port panel.</summary>
    public SerialPortViewModel Serial { get; }

    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<string> ISerialInterfaceSelector.InterfaceIds => [.. SerialInterfaceChoices.Select(choice => choice.Id)];

    string ISerialInterfaceSelector.CurrentInterfaceId =>
        SerialInterfaceChoices.First(choice => choice.Value == _session.SerialInterface).Id;

    bool ISerialInterfaceSelector.SelectInterface(string id)
    {
        var choice = SerialInterfaceChoices.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        if (choice.Id is null)
        {
            return false;
        }

        if (choice.Value != _session.SerialInterface)
        {
            // The same rebuild as a region or SID change; the cartridge panel follows the new machine.
            ReconfigureAsync(SelectedRegion, SelectedSidModel, _session.DiskMode, serialInterface: choice.Value);
            CartridgeSlot.RefreshState();
            _ = _userSettingsService.UpdateAsync(s =>
            {
                Dictionary<string, string> copy = new(s.MachineProfiles, StringComparer.OrdinalIgnoreCase)
                {
                    [SerialInterfaceSettingKey] = choice.Id
                };
                return s with { MachineProfiles = copy };
            });
        }

        return true;
    }

    public EmulatorViewModel(
        C64EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(
            serialLink,
            localizationService,
            () => true,
            interfaceSelector: this,
            interfaceNameKeys: SerialInterfaceNameKeys);
        _audioPlayer = new WinMmAudioStreamPlayer(_session.ReadAudioSamples, _session.AudioSampleRate);

        AvailableRegions = [TvStandard.Pal, TvStandard.Ntsc];
        AvailableSidModels = [SidModel.Mos6581, SidModel.Mos8580];
        AvailableRomSets = C64EmulatorSession.AvailableRomSets;
        AvailableProfileIds = AvailableRomSets.Select(r => r.Id).ToArray();
        AvailableSpeedModes =
        [
            new SpeedModeOption(EmulatorSpeedMode.Realtime100, "100%"),
            new SpeedModeOption(EmulatorSpeedMode.Unlimited, "Unlimited")
        ];
        SelectedSpeedMode = AvailableSpeedModes[0];

        Datassette = new DatassetteViewModel(_session, _localizationService);
        CartridgeSlot = new CartridgeSlotViewModel(_session, _localizationService);
        // An insert can take the expansion port from a SwiftLink; the panel must show that even when no UI timer runs.
        CartridgeSlot.CartridgeInserted += (_, replacedSerialInterface) =>
        {
            Serial.Refresh();
            if (replacedSerialInterface)
            {
                ActionStatusText = _localizationService.GetString("Emulator_SerialInterfaceReplacedByCartridge");
            }
        };
        Drive1541 = new Drive1541ViewModel(_session, _localizationService, OnDiskModeChanged);
        Controller = new EmulatorControllerViewModel(_session, userSettingsService, _localizationService, gamepadInputService);
        Debugger = new DebuggerViewModel(_session, _localizationService, PresentLatestFrameOnUi);

        _isSyncing = true;
        try
        {
            C64RomSetProfile? savedRomSet = null;
            if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId))
            {
                savedRomSet = AvailableRomSets.FirstOrDefault(
                    r => string.Equals(r.Id, savedProfileId, StringComparison.OrdinalIgnoreCase));
            }

            // The rom set and the serial interface the user chose last time take one rebuild.
            C64RomSetProfile? romSet = savedRomSet is null || savedRomSet == _session.SelectedRomSet ? null : savedRomSet;
            C64SerialInterface? serialInterface = SavedSerialInterface() is { } saved && saved != _session.SerialInterface ? saved : null;
            if (romSet is not null || serialInterface is not null)
            {
                _session.Reconfigure(_session.Region, _session.SidModel, _session.DiskMode, romSet, serialInterface);
            }

            SelectedRegion = _session.Region;
            SelectedSidModel = _session.SidModel;
            SelectedRomSet = _session.SelectedRomSet;
            RomBadgeText = "ROM: ...";
            IsBooting = true;
            BootProgressPercent = 0;
            SyncAudioFromSettings(_userSettingsService.Current);
        }
        finally
        {
            _isSyncing = false;
        }

        // A remembered SwiftLink or Turbo232 stops save states from the start, although nothing was chosen in this run.
        if (SavedSerialInterface() is { } remembered && C64EmulatorSession.UsesExpansionPort(remembered))
        {
            ActionStatusText = _localizationService.GetString("Emulator_StateSerialInterfaceUnavailable");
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

    public override string Title => _localizationService.GetString("Emulator_Title");

    public IReadOnlyList<TvStandard> AvailableRegions { get; }

    public IReadOnlyList<SidModel> AvailableSidModels { get; }

    public IReadOnlyList<C64RomSetProfile> AvailableRomSets { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public string SelectedProfileId => SelectedRomSet.Id;

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public IReadOnlyList<SpeedModeOption> AvailableSpeedModes { get; }

    public DatassetteViewModel Datassette { get; }

    public CartridgeSlotViewModel CartridgeSlot { get; }

    public Drive1541ViewModel Drive1541 { get; }

    public EmulatorControllerViewModel Controller { get; }

    public DebuggerViewModel Debugger { get; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; }

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; } = MonitorPhosphorMode.Color;

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    [ObservableProperty]
    public partial bool IsRecordingWav { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

    [ObservableProperty]
    public partial string? ActionStatusText { get; set; }

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool IsBooting { get; set; }

    [ObservableProperty]
    public partial double BootProgressPercent { get; set; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsPoweredOn { get; set; } = true;

    [ObservableProperty]
    public partial TvStandard SelectedRegion { get; set; }

    [ObservableProperty]
    public partial SidModel SelectedSidModel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedProfileId))]
    public partial C64RomSetProfile SelectedRomSet { get; set; } = C64EmulatorSession.AvailableRomSets[0];

    [ObservableProperty]
    public partial SpeedModeOption? SelectedSpeedMode { get; set; }

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = "PAL 50 Hz • 0.0 FPS";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = "SID • 80%";

    public override void OnNavigatedTo()
    {
        // Return immediately (0 ms UI block): show splash screen while booting asynchronously on the background thread
        SyncAudioFromSettings(_userSettingsService.Current);
        if (!IsPoweredOn)
        {
            return;
        }

        IsRunning = true;
        _isRunningFlag = true;
        _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
        _audioPlayer.Start();
        StartEmulationThread(bootRequired: !_hasBootedOnce);
        _uiPresentTimer?.Start();
    }

    public override void OnNavigatedFrom()
    {
        _uiPresentTimer?.Stop();
        _audioPlayer.Stop();
        StopEmulationThread();
        IsRunning = false;
    }

    partial void OnSelectedRegionChanged(TvStandard value)
    {
        if (_isSyncing)
        {
            return;
        }

        ReconfigureAsync(value, SelectedSidModel, _session.DiskMode);
    }

    partial void OnSelectedSidModelChanged(SidModel value)
    {
        if (_isSyncing)
        {
            return;
        }

        ReconfigureAsync(SelectedRegion, value, _session.DiskMode);
    }

    partial void OnSelectedRomSetChanged(C64RomSetProfile value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        ReconfigureAsync(SelectedRegion, SelectedSidModel, _session.DiskMode, value);
        _ = _userSettingsService.UpdateAsync(s =>
        {
            Dictionary<string, string> copy = new(s.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [MachineId] = value.Id
            };
            return s with { MachineProfiles = copy };
        });
    }

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value)
    {
        if (_isSyncing)
        {
            return;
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
        DispatchUi(PresentLatestFrameOnUi);
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        C64RomSetProfile? match = AvailableRomSets.FirstOrDefault(
            r => string.Equals(r.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        SelectedRomSet = match;
        return true;
    }

    partial void OnSelectedSpeedModeChanged(SpeedModeOption? value)
    {
        bool unlimited = value?.Mode == EmulatorSpeedMode.Unlimited;
        _isUnlimitedSpeedFlag = unlimited;
        _audioPlayer.SetPaused(!IsPoweredOn || !_isRunningFlag || unlimited);
    }

    private void OnDiskModeChanged(DiskEmulationMode mode)
    {
        ReconfigureAsync(SelectedRegion, SelectedSidModel, mode);
    }

    private void ReconfigureAsync(TvStandard region, SidModel sidModel, DiskEmulationMode diskMode, C64RomSetProfile? romSet = null, C64SerialInterface? serialInterface = null)
    {
        bool wasActive = _emuThread is not null;
        StopEmulationThread();
        _screenBitmap = null;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        _hasBootedOnce = false;
        IsBooting = IsPoweredOn;
        BootProgressPercent = 0;

        if (wasActive || _uiPresentTimer is not null)
        {
            _session.Reconfigure(region, sidModel, diskMode, romSet, serialInterface);
            RefreshPeripherals(); // the rebuild drops the disk and tape; the panels must show that before the thread restarts
            if (wasActive && IsPoweredOn)
            {
                IsRunning = true;
                _isRunningFlag = true;
                StartEmulationThread(bootRequired: true);
            }
        }
        else
        {
            _session.Reconfigure(region, sidModel, diskMode, romSet, serialInterface);
            RefreshPeripherals();
            if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
            {
                Debugger.Refresh();
            }
        }
    }

    [RelayCommand]
    private void TogglePower()
    {
        if (IsPoweredOn)
        {
            PowerOff();
        }
        else
        {
            PowerOn();
        }
    }

    [RelayCommand]
    private void ToggleRunPause()
    {
        if (!IsPoweredOn)
        {
            PowerOn();
            return;
        }

        if (IsRunning)
        {
            Stop();
        }
        else
        {
            Start();
        }
    }

    [RelayCommand]
    private void ResetMachine()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        StopEmulationThread();
        _hasBootedOnce = false;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        IsBooting = true;
        BootProgressPercent = 0;
        _session.Reset();
        IsRunning = true;
        _isRunningFlag = true;
        if (_uiPresentTimer is not null)
        {
            StartEmulationThread(bootRequired: true);
        }
    }

    [RelayCommand]
    private void SendCommandText()
    {
        if (string.IsNullOrWhiteSpace(CommandInputText))
        {
            return;
        }

        _session.TypeAscii(CommandInputText.ToUpperInvariant() + "\r");
        CommandInputText = string.Empty;
    }

    [RelayCommand]
    private void PressRunStop() => _session.PressRunStop();

    [RelayCommand]
    private void PulseRestore() => _session.PulseRestore();

    partial void OnShowDebuggerChanged(bool value)
    {
        if (value) Debugger.Refresh();
    }

    public string CpuArchitecture => "MOS 6502";

    public bool IsDebuggerOpen
    {
        get => ShowDebugger;
        set => ShowDebugger = value;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        _session.EnsureInitialized();
        C64CpuRegisters regs = _session.ReadCpuRegisters();
        return
        [
            new("PC", regs.Pc, 16),
            new("A", regs.A, 8),
            new("X", regs.X, 8),
            new("Y", regs.Y, 8),
            new("SP", regs.Sp, 8),
            new("P", regs.P, 8)
        ];
    }

    public byte[] ReadMemory(ushort address, int length)
    {
        _session.EnsureInitialized();
        return _session.ReadMemory(address, length);
    }

    public string DisassembleAt(ushort address, int instructionCount)
    {
        _session.EnsureInitialized();
        return _session.DisassembleAt(address, instructionCount);
    }

    public void StepInstruction()
    {
        _session.EnsureInitialized();
        _session.StepInstruction();
        PresentLatestFrameOnUi();
        if (ShowDebugger) Debugger.Refresh();
    }

    public bool ToggleBreakpoint(ushort address)
    {
        bool added = _session.ToggleBreakpoint(address);
        if (ShowDebugger) Debugger.Refresh();
        return added;
    }

    public void ClearBreakpoints()
    {
        _session.ClearBreakpoints();
        if (ShowDebugger) Debugger.Refresh();
    }

    public IReadOnlyList<ushort> GetBreakpoints() => _session.GetBreakpoints();

    public string StateFileExtension => ".c64state";

    [RelayCommand]
    private void QuickSave()
    {
        _ = ((IEmulatorStateController)this).QuickSave();
    }

    /// <summary>Why save states cannot be taken or loaded now, or null. A cartridge in the expansion port stops them.</summary>
    private string? SaveStateRefusal() => _session.InstalledCartridge switch
    {
        null => null,
        SwiftLinkCartridge => _localizationService.GetString("Emulator_StateSerialInterfaceUnavailable"),
        _ => _localizationService.GetString("Emulator_StateCartridgeUnavailable"),
    };

    bool IEmulatorStateController.QuickSave()
    {
        _stateRefusal = null;
        if (!IsPoweredOn)
        {
            return RefuseState(_localizationService.GetString("Emulator_StatePoweredOff"));
        }

        if (SaveStateRefusal() is { } refusal)
        {
            return RefuseState(refusal);
        }

        _session.EnsureInitialized();
        _quickSaveSlot = _session.CaptureSaveState();
        HasQuickSave = true;
        ActionStatusText = _localizationService.GetString("Emulator_QuickSavedStatus");
        return true;
    }

    [RelayCommand(CanExecute = nameof(HasQuickSave))]
    private void QuickLoad()
    {
        _ = ((IEmulatorStateController)this).QuickLoad();
    }

    bool IEmulatorStateController.QuickLoad()
    {
        _stateRefusal = null;
        if (!IsPoweredOn)
        {
            return RefuseState(_localizationService.GetString("Emulator_StatePoweredOff"));
        }

        if (_quickSaveSlot is null)
        {
            return RefuseState(_localizationService.GetString("Emulator_StateNoQuickSave"));
        }

        if (SaveStateRefusal() is { } refusal)
        {
            return RefuseState(refusal);
        }

        _session.RestoreSaveState(_quickSaveSlot);
        _frameBlender.Reset();
        _lastPresentedVersion = -1;
        PresentLatestFrameOnUi();
        if (ShowDebugger) Debugger.Refresh();
        ActionStatusText = _localizationService.GetString("Emulator_QuickLoadedStatus");
        return true;
    }

    public bool SaveStateToFile(string filePath)
    {
        _stateRefusal = null;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        if (!IsPoweredOn)
        {
            return RefuseState(_localizationService.GetString("Emulator_StatePoweredOff"));
        }

        if (SaveStateRefusal() is { } refusal)
        {
            return RefuseState(refusal);
        }

        _session.EnsureInitialized();
        byte[] bytes = _session.CaptureSaveState().Serialize();
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(filePath, bytes);
        ActionStatusText = _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath));
        return true;
    }

    public bool LoadStateFromFile(string filePath)
    {
        _stateRefusal = null;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        if (!IsPoweredOn)
        {
            return RefuseState(_localizationService.GetString("Emulator_StatePoweredOff"));
        }

        if (!File.Exists(filePath))
        {
            return RefuseState(_localizationService.GetString("Emulator_StateFileMissing"));
        }

        if (SaveStateRefusal() is { } refusal)
        {
            return RefuseState(refusal);
        }

        try
        {
            C64SaveState state = C64SaveState.Deserialize(File.ReadAllBytes(filePath));
            _session.RestoreSaveState(state);
            _frameBlender.Reset();
            _lastPresentedVersion = -1;
            PresentLatestFrameOnUi();
            if (ShowDebugger) Debugger.Refresh();
            ActionStatusText = _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            ActionStatusText = ex.Message;
            return false;
        }
    }

    string? IEmulatorStateRefusal.LastStateRefusal => _stateRefusal;

    /// <summary>Shows why a save or load is refused and returns false, so the caller stays one line.</summary>
    private bool RefuseState(string reason)
    {
        _stateRefusal = reason;
        ActionStatusText = reason;
        return false;
    }

    [RelayCommand]
    private void SaveStateFile()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Emulator_SaveStateTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            FileName = "c64-state.c64state",
            Filter = "C64 Save State (*.c64state)|*.c64state|All files (*.*)|*.*"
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
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            Filter = "C64 Save State (*.c64state)|*.c64state|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = LoadStateFromFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Emulator_ScreenshotTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            FileName = string.Create(CultureInfo.InvariantCulture, $"c64-{DateTime.Now:yyyyMMdd-HHmmss}.png"),
            Filter = "PNG Image (*.png)|*.png"
        };

        if (dialog.ShowDialog() == true)
        {
            SaveScreenshotToFile(dialog.FileName);
            ActionStatusText = _localizationService.Format("Emulator_ScreenshotSavedFormat", Path.GetFileName(dialog.FileName));
        }
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!_session.TryGetLatestFrame(out uint[] pixels, out int w, out int h))
        {
            return false;
        }

        int pixelCount = w * h;
        if (_frameBlender.PixelCount == pixelCount)
        {
            _frameBlender.Compose(EnableFrameBlending, pixels.AsSpan(0, pixelCount));
        }

        PngFrameExporter.ApplyPhosphorFilter(pixels.AsSpan(0, pixelCount), PhosphorMode);
        return PngFrameExporter.SaveBgra32(filePath, pixels, w, h);
    }

    public bool StartWavRecording(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        _session.StartWavRecording(filePath);
        IsRecordingWav = true;
        ActionStatusText = _localizationService.Format("Emulator_WavRecordingFormat", Path.GetFileName(filePath));
        return true;
    }

    public string? StopWavRecording()
    {
        string? path = _session.StopWavRecording();
        IsRecordingWav = false;
        if (path is not null)
        {
            ActionStatusText = _localizationService.Format("Emulator_WavSavedFormat", Path.GetFileName(path));
        }

        return path;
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
            Title = _localizationService.GetString("Emulator_WavTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            FileName = string.Create(CultureInfo.InvariantCulture, $"c64-sid-{DateTime.Now:yyyyMMdd-HHmmss}.wav"),
            Filter = "WAV Audio (*.wav)|*.wav"
        };

        if (dialog.ShowDialog() == true)
        {
            _ = StartWavRecording(dialog.FileName);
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
                _screenBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
                ScreenImage = _screenBitmap;
            }

            _screenBitmap.WritePixels(new Int32Rect(0, 0, width, height), _presentFrameBuffer, width * 4, 0);
        }
    }

    public void SendTextInput(string text) => _session.TypeAscii(text);

    public void SendSpecialKey(byte petsciiCode) => _session.SendKeyByte(petsciiCode);

    public void SendRestoreKey() => _session.PulseRestore();

    public string MachineId => "c64";

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode?.Mode == EmulatorSpeedMode.Unlimited;
        set => SelectedSpeedMode = AvailableSpeedModes.First(mode => (mode.Mode == EmulatorSpeedMode.Unlimited) == value);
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

    public bool IsCartridgeInserted => CartridgeSlot.HasCartridge;

    public bool InsertCartridge(string filePath) => CartridgeSlot.LoadCartridgeFromPath(filePath);

    public bool EjectCartridge()
    {
        CartridgeSlot.EjectCommand.Execute(null);
        return !CartridgeSlot.HasCartridge;
    }

    public EmulatorRuntimeStatus GetStatus() => new(
        MachineId,
        "Commodore 64",
        IsRunning,
        Drive1541.HasDisk ? Drive1541.DiskName : null,
        Datassette.HasTape ? Datassette.TapeName : null,
        Datassette.ModeText,
        null,
        IsPoweredOn);

    public bool PowerOn()
    {
        StopEmulationThread();
        IsPoweredOn = true;
        IsRunning = true;
        _isRunningFlag = true;
        _screenBitmap = null;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        _hasBootedOnce = false;
        IsBooting = true;
        BootProgressPercent = 0;

        _session.Reset();

        if (_uiPresentTimer is not null)
        {
            _audioPlayer.SetPaused(_isUnlimitedSpeedFlag);
            _audioPlayer.Start();
            StartEmulationThread(bootRequired: true);
            DispatchUi(() => _uiPresentTimer.Start());
        }

        return true;
    }

    public bool PowerOff()
    {
        IsPoweredOn = false;
        IsRunning = false;
        _isRunningFlag = false;
        IsBooting = false;
        BootProgressPercent = 0;

        DispatchUi(() => _uiPresentTimer?.Stop());
        _audioPlayer.Stop();
        StopEmulationThread();

        ScreenImage = null;
        _screenBitmap = null;
        _lastPresentedVersion = -1;
        _frameBlender.Reset();
        _hasBootedOnce = false;
        IsBooting = false;
        BootProgressPercent = 0;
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

    public bool InsertDisk(string filePath, int driveIndex = 0) => Drive1541.LoadDiskFromPath(filePath);

    public bool EjectDisk(int driveIndex = 0)
    {
        Drive1541.EjectCommand.Execute(null);
        return true;
    }

    public bool LoadTape(string filePath) => Datassette.LoadTapeFromPath(filePath);

    public bool TapeControl(string action)
    {
        switch (action.ToLowerInvariant())
        {
            case "play": Datassette.PlayCommand.Execute(null); return true;
            case "stop": Datassette.StopCommand.Execute(null); return true;
            case "rewind": Datassette.RewindCommand.Execute(null); return true;
            case "eject": Datassette.EjectCommand.Execute(null); return true;
            default: return false;
        }
    }

    public bool SendText(string text)
    {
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
        DispatchUi(() => ResetMachineCommand.Execute(null));
        return true;
    }

    public void StepSingleFrameForTest()
    {
        _session.EnsureInitialized();
        Controller.PollAndApply();
        _session.StepAndPublishFrame();
        RefreshPeripherals();
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            Debugger.Refresh();
        }
    }

    private void StartEmulationThread(bool bootRequired)
    {
        if (_emuThread is not null)
        {
            return;
        }

        if (bootRequired)
        {
            IsBooting = true;
            BootProgressPercent = 5;
        }

        CancellationTokenSource cts = new();
        _emuLoopCts = cts;
        CancellationToken ct = cts.Token;

        Thread thread = new(() => RunEmulationLoop(bootRequired, ct))
        {
            Name = "C64-EmulatorLoop",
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

    private void RunEmulationLoop(bool bootRequired, CancellationToken ct)
    {
        try
        {
            _session.EnsureInitialized();
            string romBadge = _session.UsingRealRoms
                ? $"ROM: {_session.RomSourceDescription}"
                : "ROM: Built-in Test";
            DispatchUi(() => RomBadgeText = romBadge);

            if (bootRequired)
            {
                // Run fast unthrottled boot burst off the UI thread so READY. appears quickly behind the splash screen
                for (int i = 1; i <= BootFrameCount && !ct.IsCancellationRequested; i++)
                {
                    _session.StepFrame();
                    if ((i & 7) == 0 || i == BootFrameCount)
                    {
                        double pct = Math.Min(100.0, i * 100.0 / BootFrameCount);
                        DispatchUi(() => BootProgressPercent = pct);
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    return;
                }

                _session.StepAndPublishFrame();
                _hasBootedOnce = true;
                DispatchUi(() =>
                {
                    BootProgressPercent = 100;
                    IsBooting = false;
                });
            }

            long nextFrameTicks = Stopwatch.GetTimestamp();
            double tickFrequency = Stopwatch.Frequency;

            while (!ct.IsCancellationRequested)
            {
                if (!_isRunningFlag)
                {
                    Thread.Sleep(16);
                    nextFrameTicks = Stopwatch.GetTimestamp();
                    continue;
                }

                bool hitBreakpoint = _session.StepAndPublishFrame();
                Interlocked.Increment(ref _emuFramesCompleted);

                if (hitBreakpoint)
                {
                    _isRunningFlag = false;
                    _audioPlayer.SetPaused(true);
                    DispatchUi(() =>
                    {
                        IsRunning = false;
                        ShowDebugger = true;
                        Debugger.Refresh();
                        ActionStatusText = _localizationService.GetString("Emulator_BreakpointHitStatus");
                    });
                    continue;
                }

                if (_isUnlimitedSpeedFlag)
                {
                    nextFrameTicks = Stopwatch.GetTimestamp();
                    continue;
                }

                // Exact hardware frame period: PAL 19656/985248 s (50.1245 Hz), NTSC 17095/1022727 s (59.8261 Hz)
                C64RegionTiming timing = C64RegionTiming.For(_session.Region == TvStandard.Ntsc);
                long framePeriodTicks = (long)Math.Round(tickFrequency * timing.FrameCycles / timing.ClockHz);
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

                    // Fine sub-millisecond spin-wait for exact 100.00% hardware timing & jitter-free SID audio
                    while (!ct.IsCancellationRequested && !_isUnlimitedSpeedFlag && Stopwatch.GetTimestamp() < nextFrameTicks)
                    {
                        Thread.SpinWait(40);
                    }
                }
                else if (remainingTicks < -framePeriodTicks * 3)
                {
                    // Prevent spiral of death after OS sleep/breakpoint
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
        Serial.Refresh();
        if (_disposed || !IsPoweredOn)
        {
            return;
        }

        if (_isRunningFlag && !IsBooting)
        {
            Controller.PollAndApply();
        }

        PresentLatestFrameOnUi();

        RefreshPeripherals();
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

            C64RegionTiming timing = C64RegionTiming.For(SelectedRegion == TvStandard.Ntsc);
            double nominalFps = (double)timing.ClockHz / timing.FrameCycles;
            double speedPct = nominalFps > 0 ? fps / nominalFps * 100.0 : 0;
            string std = SelectedRegion == TvStandard.Ntsc ? "NTSC" : "PAL";
            string modeSuffix = _isUnlimitedSpeedFlag ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"{std} • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    private void RefreshPeripherals()
    {
        Datassette.RefreshState();
        CartridgeSlot.RefreshState();
        Drive1541.RefreshState();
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
            uiDispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
    }

    private void OnUserSettingsChanged(object? sender, Configuration.UserSettings settings)
    {
        SyncAudioFromSettings(settings);
        Controller.RefreshFromSettings();
    }

    private void SyncAudioFromSettings(Configuration.UserSettings settings)
    {
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);
        string badge = settings.AudioMuted
            ? "SID • Muted"
            : string.Create(CultureInfo.InvariantCulture, $"SID • {Math.Clamp(settings.AudioVolumePercent, 0, 100)}%");
        DispatchUi(() => AudioBadgeText = badge);
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
        RefreshPeripherals();
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            Debugger.Refresh();
        }
    }

    public void Dispose()
    {
        Serial.Dispose();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _uiPresentTimer?.Stop();
        _session.StopWavRecording();
        _audioPlayer.Dispose();
        StopEmulationThread();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
