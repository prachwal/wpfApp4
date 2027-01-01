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
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Modules.Emulator.Behaviors;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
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
    MachineViewModelBase,
    IEmulatorKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorProgramDiskController,
    IEmulatorCaptureController,
    IEmulatorSerialHost,
    ISerialInterfaceSelector,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorJoystickController,
    IEmulatorCartridgeController,
    IEmulatorCopyExpansions,
    IEmulatorWiC64Status,
    IEmulatorRrNetStatus,
    IEmulatorPrinterController,
    IEmulatorPrinterNotifications,
    IEmulatorProfileSelector,
    IEmulatorConfigurationController,
    IEmulatorCiaRevision,
    IEmulatorStateController,
    IEmulatorStateRefusal,
    IEmulatorDebuggerController,
    IEmulatorPointerInput,
    IEmulatorOnScreenKeyboard,
    IC64OnScreenKeySink,
    IEmulatorPortsController
{
    private const int BootFrameCount = 145;

    private readonly C64EmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly ExpansionSet<C64EmulatorSession> _expansionSet;
    private readonly C64OnScreenKeyboardViewModel _onScreenKeyboard;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private long _lastFpsFrameCount;
    private volatile bool _hasBootedOnce;
    private volatile bool _bootRequired;
    private string? _stateRefusal;
    private int _debuggerRefreshDivider;
    private bool _isSyncing;
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _activeConfiguration;

    public ConfigurationCatalog Catalog => C64Configurations.Catalog;
    public IRomSetCatalog RomSets => new ProfileRomSetCatalog(Catalog, C64EmulatorSession.MissingRoms);
    public MachineConfiguration Configuration => _configuration ??= FromSession();
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _activeConfiguration ??= FromSession() : null;
    public string? ConfigurationRefusal { get; private set; }
    public string ConfigurationSummaryText => ConfigurationSummary.Describe(this, Loc);

    private MachineConfiguration FromSession()
    {
        string region = _session.Region == TvStandard.Ntsc ? "ntsc" : "pal";
        var preset = Catalog.Presets.Single(p => p.Id == $"c64-{region}-{_session.SelectedRomSet.Id}");
        return preset with { Parameters = new Dictionary<string, string>(preset.Parameters ?? new Dictionary<string, string>(), StringComparer.Ordinal)
        {
            ["romSet"] = _session.SelectedRomSet.Id, ["region"] = region,
            ["sid"] = _session.SidModel == SidModel.Mos8580 ? "8580" : "6581"
        }};
    }

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Catalog.Board(configuration.BoardKey) is null) return false;
        _ = ActiveConfiguration;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        return true;
    }

    private void SyncConfiguration()
    {
        _configuration = _activeConfiguration = FromSession();
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
    }

    private bool PrepareConfiguration()
    {
        var configuration = Configuration;
        string regionId = configuration.Parameter("region", "pal")!;
        long clock = regionId == "ntsc" ? 1022727 : 985248;
        if (!new ConfigurationValidator(Catalog).ValidateForStart(configuration, RomSets).IsValid
            || (configuration.NumberParameter(MachineConfiguration.ClockParameter) is { } selectedClock && selectedClock != clock))
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }
        var rom = AvailableRomSets.Single(set => set.Id == configuration.Parameter("romSet", "original"));
        var region = regionId == "ntsc" ? TvStandard.Ntsc : TvStandard.Pal;
        var sid = configuration.Parameter("sid", "6581") == "8580" ? SidModel.Mos8580 : SidModel.Mos6581;
        if (rom != _session.SelectedRomSet || region != _session.Region || sid != _session.SidModel)
        {
            ReconfigureAsync(region, sid, _session.DiskMode, rom);
            _isSyncing = true;
            try { SelectedRegion = region; SelectedSidModel = sid; SelectedRomSet = rom; }
            finally { _isSyncing = false; }
            SaveProfile();
            SaveSidModel(sid);
        }
        _activeConfiguration = configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        return true;
    }

    /// <summary>The MachineProfiles key of the serial interface the user chose; it is restored at the next start.</summary>
    private readonly string _serialInterfaceSettingKey;
    private readonly string _sidSettingKey;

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
        _userSettingsService.Current.MachineProfiles.TryGetValue(_serialInterfaceSettingKey, out string? id)
        && SerialInterfaceChoices.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) is { Id: not null } choice
            ? choice.Value
            : null;

    private SidModel? SavedSidModel() =>
        _userSettingsService.Current.MachineProfiles.TryGetValue(_sidSettingKey, out string? id) ? id switch
        {
            "6581" => SidModel.Mos6581,
            "8580" => SidModel.Mos8580,
            _ => null
        } : null;

    /// <summary>The serial port panel.</summary>
    public SerialPortViewModel Serial { get; }

    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("iec", "IEC Serial", MachinePortKind.Iec, MachinePortGroup.CommodoreBus, "6-pin DIN (1541 / 1571 / IEC Printer)"),
        new("user-port", "User Port", MachinePortKind.UserPort, MachinePortGroup.SerialParallel,
            _session.WiC64Attached ? "24-pin edge (WiC64)" : "24-pin edge (RS-232 / WiC64)"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Control Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Control Port 2", IsHotPlugSupported: true),
        new("cassette", "Cassette (Datasette)", MachinePortKind.Tape, MachinePortGroup.CommodoreBus, "6-pin edge (1530 C2N)"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "8-pin DIN (Composite / S-Video / Audio) + RF")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge-reu", "Cartridge / REU Expansion Slot", MachinePortKind.Cartridge, MachinePortGroup.CommodoreBus,
            _session.ReuSizeKb is { } reuKb ? $"44-pin Expansion Port (REU {reuKb} KB)" : "44-pin Expansion Port (Cartridge / REU)")
    ];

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

        if (_session.WiC64Attached && choice.Value is C64SerialInterface.UserPort or C64SerialInterface.Up9600)
            return false;
        if (_session.RrNetAttached && C64EmulatorSession.UsesExpansionPort(choice.Value)) return false;
        if (_session.ReuSizeKb is not null && C64EmulatorSession.UsesExpansionPort(choice.Value)) return false;

        if (choice.Value != _session.SerialInterface)
        {
            // The same rebuild as a region or SID change; the cartridge panel follows the new machine.
            ReconfigureAsync(SelectedRegion, SelectedSidModel, _session.DiskMode, serialInterface: choice.Value);
            OnPropertyChanged(nameof(CanAttachWiC64));
            OnPropertyChanged(nameof(CanAttachRrNet));
            OnPropertyChanged(nameof(Expansions));
            CartridgeSlot.RefreshState();
            _ = _userSettingsService.UpdateAsync(s =>
            {
                Dictionary<string, string> copy = new(s.MachineProfiles, StringComparer.OrdinalIgnoreCase)
                {
                    [_serialInterfaceSettingKey] = choice.Id
                };
                return s with { MachineProfiles = copy };
            });
        }

        return true;
    }

    public bool CanAttachWiC64 => _session.SerialInterface is not (C64SerialInterface.UserPort or C64SerialInterface.Up9600);
    public bool IsWiC64Attached
    {
        get => _session.WiC64Attached;
        set => SetExpansionAttached("wic64", value);
    }

    public WiC64Status? WiC64Status => _session.WiC64Status;
    public string WiC64StatusText => WiC64Status is { } status
        ? _localizationService.Format("Emulator_WiC64Status", status.LastCommand is { } command ? $"${command:X2}" : "—",
            status.LastAddress ?? "—", status.IsBusy ? "…" : status.LastStatus?.ToString(CultureInfo.InvariantCulture) ?? "—")
        : string.Empty;

    public bool IsRrNetAttached
    {
        get => _session.RrNetAttached;
        set => SetExpansionAttached("rrnet", value);
    }
    public RrNetStatus? RrNetStatus => _session.WithExpansionPort(port =>
        port?.Cartridge is RrNetCartridge card
            ? new RrNetStatus(card.MacAddress, card.SentFrames, card.ReceivedFrames, card.DroppedFrames, "internal") : null);
    public string RrNetStatusText => RrNetStatus is { } status
        ? _localizationService.Format("Emulator_RrNetStatus", status.MacAddress, status.SentFrames, status.ReceivedFrames, status.DroppedFrames)
        : string.Empty;
    public bool CanAttachRrNet => IsRrNetAttached ||
        (!C64EmulatorSession.UsesExpansionPort(_session.SerialInterface) && _session.InstalledCartridge is null);

    private static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(PrinterTransport.Iec).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    /// <summary>The printers are in the same list as the other devices of this copy, so the start page keeps the one that is attached.</summary>
    public IReadOnlyList<string> CopyExpansionIds => ["wic64", "rrnet", .. PrinterExpansionViewModel.CopyExpansionIds(PrinterExpansionChoices), .. _expansionSet.CopyExpansionIds];
    public IReadOnlyList<EmulatorExpansion> Expansions =>
        [new("wic64", "WiC64", CanAttachWiC64, IsWiC64Attached,
            CanAttachWiC64 ? null : _localizationService.GetString("Emulator_WiC64PortBusy")),
         new("rrnet", "RR-Net", CanAttachRrNet, IsRrNetAttached,
            CanAttachRrNet ? null : _localizationService.GetString("Emulator_RrNetPortBusy")),
         .. PrinterExpansionViewModel.CreateExpansions(PrinterExpansionChoices, CanUsePrinter, _session.PrinterStatus?.ProfileId,
            _localizationService.GetString("Emulator_PrinterNeedsHle")),
         .. _expansionSet.Expansions];

    /// <summary>A choice of the printer list: an empty id is no printer.</summary>
    public sealed record PrinterChoice(string Id, string Name);

    public IReadOnlyList<PrinterChoice> PrinterChoices =>
        [new(string.Empty, _localizationService.GetString("Emulator_PrinterNone")), .. PrinterExpansionChoices.Select(profile => new PrinterChoice(profile.Id, profile.Name))];

    /// <summary>The exact 1541 drives the IEC bus line by line, so a printer (a byte-level device) cannot be on it.</summary>
    public bool CanUsePrinter => _session.DiskMode != DiskEmulationMode.Exact1541;

    public string PrinterId
    {
        get => _session.PrinterStatus?.ProfileId ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(value)) SetPrinter(_session.PrinterStatus?.ProfileId, false);
            else SetPrinter(value, true);
        }
    }

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public string PrinterStatusText => PrinterStatus is { } status
        ? _localizationService.Format("Emulator_PrinterStatus", status.DeviceNumber ?? 0, status.BytesReceived)
            + (status.Overflowed ? _localizationService.GetString("Emulator_PrinterOverflow") : string.Empty)
        : CanUsePrinter ? string.Empty : _localizationService.GetString("Emulator_PrinterNeedsHle");

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    /// <summary>The printout tab next to the monitor; it is there while a printer is attached.</summary>
    public PrintoutPreviewViewModel Printout { get; }

    public PrinterPanelViewModel PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    public void ClearPrintout()
    {
        _session.ClearPrintout();
        OnPropertyChanged(nameof(PrinterStatusText));
        PrinterPanel.Refresh();
    }

    private bool SetPrinter(string? profileId, bool attached)
    {
        if (profileId is null || PrinterProfiles.Find(profileId) is not { } profile) return false;
        bool success = attached
            ? _session.SetPrinter(profile.Id)
            : _session.PrinterStatus?.ProfileId != profile.Id || _session.SetPrinter(null);
        OnPropertyChanged(nameof(PrinterId));
        OnPropertyChanged(nameof(PrinterStatusText));
        OnPropertyChanged(nameof(Expansions));
        return success;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId) ? _session.SetPrinter(null) : SetPrinter(profileId, true);
        OnPropertyChanged(nameof(PrinterId));
        OnPropertyChanged(nameof(PrinterStatusText));
        OnPropertyChanged(nameof(Expansions));
        return success;
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e) => PrinterChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void SavePrintoutAs() => PrinterPanel.SavePrintoutAsCommand.Execute(null);

    [RelayCommand]
    private void NewSheet() => PrinterPanel.NewSheetCommand.Execute(null);

    public bool SetExpansionAttached(string id, bool attached)
    {
        if (_expansionSet.Contains(id)) return _expansionSet.SetAttached(id, attached);
        if (PrinterExpansionViewModel.IsPrinterExpansion(id))
            return PrinterExpansionViewModel.SetAttached(id, attached, SetPrinter);
        if (string.Equals(id, "rrnet", StringComparison.OrdinalIgnoreCase))
        {
            bool success = _session.SetRrNetAttached(attached);
            CartridgeSlot.RefreshState();
            OnPropertyChanged(nameof(IsRrNetAttached));
            OnPropertyChanged(nameof(CanAttachRrNet));
            OnPropertyChanged(nameof(RrNetStatusText));
            OnPropertyChanged(nameof(Expansions));
            return success;
        }
        if (!string.Equals(id, "wic64", StringComparison.OrdinalIgnoreCase)) return false;
        if (!_session.SetWiC64Attached(attached)) return false;
        OnPropertyChanged(nameof(IsWiC64Attached));
        OnPropertyChanged(nameof(WiC64StatusText));
        OnPropertyChanged(nameof(Expansions));
        return true;
    }

    /// <summary>A second SID, REU or pointer device changed: the cartridge panel and the expansion list follow.</summary>
    private void OnC64ExpansionsChanged()
    {
        ResetHostPointerOnDeviceChange();
        CartridgeSlot.RefreshState();
        OnPropertyChanged(nameof(Expansions));
        OnPropertyChanged(nameof(CanAttachRrNet));
    }

    /// <summary>MCP: relative 1351 mouse motion; false when the mouse is not fitted.</summary>
    public bool SetMouse(int deltaX, int deltaY, bool leftButton) => _session.MoveMouse(deltaX, deltaY, leftButton);

    /// <summary>MCP: light pen on a visible pixel; false when the pen is not fitted.</summary>
    public bool SetLightPen(int x, int y, bool pressed) => _session.SetLightPen(x, y, pressed);

    /// <summary>The on-screen keyboard panel; the view binds to it.</summary>
    public C64OnScreenKeyboardViewModel OnScreenKeyboard => _onScreenKeyboard;

    bool IEmulatorOnScreenKeyboard.IsOnScreenKeyboardVisible
    {
        get => _onScreenKeyboard.IsVisible;
        set => _onScreenKeyboard.IsVisible = value;
    }

    IReadOnlyList<string> IEmulatorOnScreenKeyboard.OnScreenKeyIds => _onScreenKeyboard.KeyIds;

    bool IEmulatorOnScreenKeyboard.PressOnScreenKey(string keyId) => _onScreenKeyboard.Press(keyId);

    // The on-screen keyboard presses the matrix of the running machine; the same calls as the physical keys' SHIFT and CBM use.
    void IC64OnScreenKeySink.SetMatrixKey(int row, int column, bool pressed) => _session.SetMatrixKey(row, column, pressed);

    void IC64OnScreenKeySink.PulseRestore() => _session.PulseRestore();

    public EmulatorViewModel(
        C64EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepadInputService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        MachineCopy? machineCopy = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread))
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _serialInterfaceSettingKey = machineCopy is { Number: > 1 }
            ? string.Create(CultureInfo.InvariantCulture, $"c64-{machineCopy.Number}.serial-interface")
            : "c64.serial-interface";
        _sidSettingKey = machineCopy is { Number: > 1 }
            ? string.Create(CultureInfo.InvariantCulture, $"c64-{machineCopy.Number}.sid")
            : "c64.sid";
        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _expansionSet = new ExpansionSet<C64EmulatorSession>(session, C64Expansions.All, localizationService, OnC64ExpansionsChanged);
        _onScreenKeyboard = new C64OnScreenKeyboardViewModel(this, key => localizationService.GetString(key));
        InitializeDisplayOptions(false, MonitorPhosphorMode.Color);
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(
            serialLink,
            localizationService,
            () => true,
            interfaceSelector: this,
            interfaceNameKeys: SerialInterfaceNameKeys);
        Printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localizationService,
            [.. PrinterProfiles.For(PrinterTransport.Iec).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))],
            SetPrinterPanelSelection, "EmulatorPrinter", "c64");
        _session.PrinterChanged += OnSessionPrinterChanged;
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "C64-SidAudio");

        AvailableRegions = [TvStandard.Pal, TvStandard.Ntsc];
        AvailableSidModels = [SidModel.Mos6581, SidModel.Mos8580];
        AvailableRomSets = C64EmulatorSession.AvailableRomSets;
        AvailableProfileIds = [.. C64Configurations.Catalog.Presets.Select(p => p.Id)];
        AvailableSpeedModes =
        [
            new SpeedModeOption(EmulatorSpeedMode.Realtime100, "100%"),
            new SpeedModeOption(EmulatorSpeedMode.Unlimited, "Unlimited")
        ];
        SelectedSpeedMode = AvailableSpeedModes[0];

        Datassette = new DatassetteViewModel(_session, _localizationService);
        CartridgeSlot = new CartridgeSlotViewModel(_session, _localizationService);
        CartridgeSlot.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CartridgeSlotViewModel.HasCartridge)) return;
            OnPropertyChanged(nameof(IsRrNetAttached));
            OnPropertyChanged(nameof(CanAttachRrNet));
            OnPropertyChanged(nameof(Expansions));
        };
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
        Debugger = new DebuggerViewModel(_session, _localizationService, PresentFrame);

        _isSyncing = true;
        try
        {
            C64RomSetProfile? savedRomSet = null;
            TvStandard region = _session.Region;
            SidModel sid = _session.SidModel;
            if (_userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedProfileId))
            {
                var preset = C64Configurations.Catalog.Presets.FirstOrDefault(p => p.Id == savedProfileId);
                savedRomSet = AvailableRomSets.FirstOrDefault(
                    r => string.Equals(r.Id, preset?.Parameter("romSet") ?? savedProfileId, StringComparison.OrdinalIgnoreCase));
                if (savedRomSet is not null && !C64EmulatorSession.CanLoadRomSet(savedRomSet))
                {
                    savedRomSet = AvailableRomSets.Single(set => set.Id == "builtin");
                    ActionStatusText = _localizationService.GetString("Emulator_C64RomUnavailable");
                }
                else if (preset is not null && savedRomSet is not null)
                {
                    region = preset.Parameter("region") == "ntsc" ? TvStandard.Ntsc : TvStandard.Pal;
                    sid = preset.Parameter("sid") == "8580" ? SidModel.Mos8580 : SidModel.Mos6581;
                }
            }

            sid = SavedSidModel() ?? sid;
            // The saved hardware choices take one rebuild.
            C64RomSetProfile? romSet = savedRomSet is null || savedRomSet == _session.SelectedRomSet || !C64EmulatorSession.CanLoadRomSet(savedRomSet) ? null : savedRomSet;
            C64SerialInterface? serialInterface = SavedSerialInterface() is { } saved && saved != _session.SerialInterface ? saved : null;
            if (romSet is not null || serialInterface is not null || region != _session.Region || sid != _session.SidModel)
            {
                _session.Reconfigure(region, sid, _session.DiskMode, romSet, serialInterface);
            }

            SelectedRegion = _session.Region;
            SelectedSidModel = _session.SidModel;
            SelectedCiaRevision = _session.CiaRevision;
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
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Emulator_Title");

    public IReadOnlyList<TvStandard> AvailableRegions { get; }

    public IReadOnlyList<SidModel> AvailableSidModels { get; }

    public IReadOnlyList<Cia6526Revision> AvailableCiaRevisions { get; } = [Cia6526Revision.Mos6526, Cia6526Revision.Mos6526A];

    private static readonly (string Id, Cia6526Revision Value)[] CiaRevisionChoices = [("6526", Cia6526Revision.Mos6526), ("6526a", Cia6526Revision.Mos6526A)];

    IReadOnlyList<string> IEmulatorCiaRevision.CiaRevisionIds => [.. CiaRevisionChoices.Select(choice => choice.Id)];

    string IEmulatorCiaRevision.SelectedCiaRevisionId => CiaRevisionChoices.First(choice => choice.Value == SelectedCiaRevision).Id;

    bool IEmulatorCiaRevision.SelectCiaRevision(string revisionId)
    {
        var choice = CiaRevisionChoices.FirstOrDefault(c => string.Equals(c.Id, revisionId, StringComparison.OrdinalIgnoreCase));
        if (choice.Id is null)
        {
            return false;
        }

        SelectedCiaRevision = choice.Value; // OnSelectedCiaRevisionChanged rebuilds the machine
        return true;
    }

    public IReadOnlyList<C64RomSetProfile> AvailableRomSets { get; }

    public IReadOnlyList<string> AvailableProfileIds { get; }

    public string SelectedProfileId => $"c64-{(SelectedRegion == TvStandard.Ntsc ? "ntsc" : "pal")}-{SelectedRomSet.Id}";

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public IReadOnlyList<MonitorScalingMode> AvailableScalingModes { get; } = Enum.GetValues<MonitorScalingMode>();

    public IReadOnlyList<SpeedModeOption> AvailableSpeedModes { get; }

    public DatassetteViewModel Datassette { get; }

    public CartridgeSlotViewModel CartridgeSlot { get; }

    public Drive1541ViewModel Drive1541 { get; }

    public EmulatorControllerViewModel Controller { get; }

    public DebuggerViewModel Debugger { get; }

    [ObservableProperty]
    public partial string? ActionStatusText { get; set; }

    [ObservableProperty]
    public partial bool IsBooting { get; set; }

    [ObservableProperty]
    public partial double BootProgressPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedProfileId))]
    public partial TvStandard SelectedRegion { get; set; }

    [ObservableProperty]
    public partial SidModel SelectedSidModel { get; set; }

    [ObservableProperty]
    public partial Cia6526Revision SelectedCiaRevision { get; set; }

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

    [ObservableProperty]
    public partial bool IsDisplayToolbarExpanded { get; set; }

    public override void OnNavigatedTo()
    {
        // Return immediately (0 ms UI block): show splash screen while booting asynchronously on the background thread
        SyncAudioFromSettings(_userSettingsService.Current);
        if (IsPoweredOn)
        {
            PrepareBoot(!_hasBootedOnce);
        }

        base.OnNavigatedTo();
    }

    partial void OnSelectedRegionChanged(TvStandard value)
    {
        if (_isSyncing)
        {
            return;
        }

        ReconfigureAsync(value, SelectedSidModel, _session.DiskMode);
        SaveProfile();
        SyncConfiguration();
    }

    partial void OnSelectedSidModelChanged(SidModel value)
    {
        if (_isSyncing)
        {
            return;
        }

        ReconfigureAsync(SelectedRegion, value, _session.DiskMode);
        SaveSidModel(value);
        SyncConfiguration();
    }

    partial void OnSelectedCiaRevisionChanged(Cia6526Revision value)
    {
        if (_isSyncing)
        {
            return;
        }

        ReconfigureAsync(SelectedRegion, SelectedSidModel, _session.DiskMode, ciaRevision: value);
    }

    partial void OnSelectedRomSetChanged(C64RomSetProfile value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        if (!C64EmulatorSession.CanLoadRomSet(value))
        {
            _isSyncing = true;
            try { SelectedRomSet = _session.SelectedRomSet; }
            finally { _isSyncing = false; }
            ActionStatusText = _localizationService.GetString("Emulator_C64RomUnavailable");
            return;
        }
        ReconfigureAsync(SelectedRegion, SelectedSidModel, _session.DiskMode, value);
        SaveProfile();
        SyncConfiguration();
    }

    private void SaveProfile()
    {
        string profileId = SelectedProfileId;
        string sidId = SelectedSidModel == SidModel.Mos8580 ? "8580" : "6581";
        _ = _userSettingsService.UpdateAsync(s =>
        {
            Dictionary<string, string> copy = new(s.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [MachineId] = profileId,
                [_sidSettingKey] = sidId
            };
            return s with { MachineProfiles = copy };
        });
    }

    private void SaveSidModel(SidModel sid)
    {
        _ = _userSettingsService.UpdateAsync(s =>
        {
            Dictionary<string, string> copy = new(s.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [_sidSettingKey] = sid == SidModel.Mos8580 ? "8580" : "6581"
            };
            return s with { MachineProfiles = copy };
        });
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        var preset = C64Configurations.Catalog.Presets.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
        string romId = preset?.Parameter("romSet") ?? profileId;
        C64RomSetProfile? match = FindProfile(AvailableRomSets, romId, r => r.Id);
        if (match is null || !C64EmulatorSession.CanLoadRomSet(match)) return false;
        if (preset is null)
        {
            SelectedRomSet = match;
            SaveProfile();
            SaveSidModel(SelectedSidModel);
            return true;
        }

        TvStandard region = preset.Parameter("region") == "ntsc" ? TvStandard.Ntsc : TvStandard.Pal;
        SidModel sid = preset.Parameter("sid") == "8580" ? SidModel.Mos8580 : SidModel.Mos6581;
        _isSyncing = true;
        try { SelectedRegion = region; SelectedSidModel = sid; SelectedRomSet = match; }
        finally { _isSyncing = false; }
        ReconfigureAsync(region, sid, _session.DiskMode, match);
        SaveProfile();
        SaveSidModel(sid);
        SyncConfiguration();
        return true;
    }

    partial void OnSelectedSpeedModeChanged(SpeedModeOption? value)
    {
        bool unlimited = value?.Mode == EmulatorSpeedMode.Unlimited;
        IsUnlimited = unlimited;
        SetAudioPaused(!IsPoweredOn || !IsRunRequested || unlimited);
    }

    private void OnDiskModeChanged(DiskEmulationMode mode)
    {
        ReconfigureAsync(SelectedRegion, SelectedSidModel, mode);
    }

    private void ReconfigureAsync(TvStandard region, SidModel sidModel, DiskEmulationMode diskMode, C64RomSetProfile? romSet = null, C64SerialInterface? serialInterface = null, Cia6526Revision? ciaRevision = null)
    {
        bool wasActive = IsLoopActive;
        StopLoop();
        DiscardScreen();
        _hasBootedOnce = false;
        IsBooting = IsPoweredOn;
        BootProgressPercent = 0;

        if (wasActive || HasPresentTimer)
        {
            _session.Reconfigure(region, sidModel, diskMode, romSet, serialInterface, ciaRevision);
            RefreshPeripherals(); // the rebuild drops the disk and tape; the panels must show that before the thread restarts
            if (wasActive && IsPoweredOn)
            {
                RequestRun();
                PrepareBoot(bootRequired: true);
                StartLoop();
            }
        }
        else
        {
            _session.Reconfigure(region, sidModel, diskMode, romSet, serialInterface, ciaRevision);
            RefreshPeripherals();
            if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
            {
                Debugger.Refresh();
            }
        }
    }

    [RelayCommand]
    private void ResetMachine()
    {
        if (!IsPoweredOn || !PrepareConfiguration())
        {
            return;
        }

        StopLoop();
        _hasBootedOnce = false;
        ResetFrameHistory();
        IsBooting = true;
        BootProgressPercent = 0;
        _session.Reset();
        RequestRun();
        if (HasPresentTimer)
        {
            PrepareBoot(bootRequired: true);
            StartLoop();
        }
    }

    [RelayCommand]
    private void SendCommandText()
    {
        if (string.IsNullOrWhiteSpace(CommandInputText))
        {
            return;
        }

        if (_session.TypeAscii(CommandInputText.ToUpperInvariant() + "\r"))
        {
            CommandInputText = string.Empty; // a refused text stays in the box
        }
    }

    [RelayCommand]
    private void PressRunStop() => _session.PressRunStop();

    [RelayCommand]
    private void PulseRestore() => _session.PulseRestore();

    protected override void OnDebuggerVisibilityChanged()
    {
        if (ShowDebugger) Debugger.Refresh();
    }

    protected override IMachineDebugSession? DebugSession => _session;

    protected override void RefreshDebugger() => Debugger.Refresh();

    public string CpuArchitecture => "MOS 6502";

    public void StepInstruction()
    {
        _session.EnsureInitialized();
        _session.StepInstruction();
        PresentFrame();
        if (ShowDebugger) Debugger.Refresh();
    }

    public string StateFileExtension => ".c64state";

    bool IEmulatorStateController.QuickSave() => QuickSaveState();

    bool IEmulatorStateController.QuickLoad() => QuickLoadState();

    /// <summary>Why save states cannot be taken or loaded now, or null. A cartridge in the expansion port stops them.</summary>
    private string? SaveStateRefusal() => _session.WiC64Attached
        ? _localizationService.GetString("Emulator_StateWiC64Unavailable")
        : _session.InstalledCartridge switch
    {
        null or ReuCartridge => null,
        SwiftLinkCartridge => _localizationService.GetString("Emulator_StateSerialInterfaceUnavailable"),
        RrNetCartridge => _localizationService.GetString("Emulator_StateRrNetUnavailable"),
        _ => _localizationService.GetString("Emulator_StateCartridgeUnavailable"),
    };

    // Each refusal is set in the order of the old code. A blank file name is refused silently, without a reason.
    protected override bool CanUseState(StateOperation operation, string? filePath)
    {
        _stateRefusal = null;
        if ((operation is StateOperation.SaveFile or StateOperation.LoadFile) && string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        if (!IsPoweredOn)
        {
            return RefuseState(_localizationService.GetString("Emulator_StatePoweredOff"));
        }

        if (operation == StateOperation.QuickLoad && !HasQuickState)
        {
            return RefuseState(_localizationService.GetString("Emulator_StateNoQuickSave"));
        }

        if (operation == StateOperation.LoadFile && !File.Exists(filePath))
        {
            return RefuseState(_localizationService.GetString("Emulator_StateFileMissing"));
        }

        if (SaveStateRefusal() is { } refusal)
        {
            return RefuseState(refusal);
        }

        return true;
    }

    protected override object CaptureQuickState()
    {
        _session.EnsureInitialized();
        return _session.CaptureSaveState();
    }

    protected override void RestoreQuickState(object state) => _session.RestoreSaveState((C64SaveState)state);

    protected override byte[] SerializeState(string filePath)
    {
        _session.EnsureInitialized();
        return _session.CaptureSaveState().Serialize();
    }

    protected override void RestoreStateBytes(string filePath, byte[] data) => _session.RestoreSaveState(C64SaveState.Deserialize(data));

    protected override bool CreatesStateFolder => true;

    protected override void AfterStateRestored()
    {
        _isSyncing = true;
        try
        {
            SelectedRegion = _session.Region;
            SelectedSidModel = _session.SidModel;
            SelectedCiaRevision = _session.CiaRevision;
            SelectedRomSet = _session.SelectedRomSet;
        }
        finally
        {
            _isSyncing = false;
        }
        SyncConfiguration();
        OnC64ExpansionsChanged();
        ResetFrameHistory();
        PresentFrame();
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    protected override void OnStateSucceeded(StateOperation operation, string filePath) => ActionStatusText = operation switch
    {
        StateOperation.QuickSave => _localizationService.GetString("Emulator_QuickSavedStatus"),
        StateOperation.QuickLoad => _localizationService.GetString("Emulator_QuickLoadedStatus"),
        StateOperation.SaveFile => _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath)),
        StateOperation.LoadFile => _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath)),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    // Only a file that cannot be read is caught; its message is shown, and no refusal reason is set.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        if (operation != StateOperation.LoadFile || exception is not (IOException or InvalidDataException or System.Text.Json.JsonException))
        {
            return false;
        }

        ActionStatusText = exception.Message;
        return true;
    }

    protected override (string Title, string FileName, string InitialDirectory, string Filter, string DefaultExt)? DescribeStateDialog(bool saving) =>
        saving
            ? (_localizationService.GetString("Emulator_SaveStateTitle"), "c64-state.c64state", SampleDirectoryLocator.Resolve("c64") ?? string.Empty, "C64 Save State (*.c64state)|*.c64state|All files (*.*)|*.*", string.Empty)
            : (_localizationService.GetString("Emulator_LoadStateTitle"), string.Empty, SampleDirectoryLocator.Resolve("c64") ?? string.Empty, "C64 Save State (*.c64state)|*.c64state|All files (*.*)|*.*", string.Empty);

    string? IEmulatorStateRefusal.LastStateRefusal => _stateRefusal;

    /// <summary>Shows why a save or load is refused and returns false, so the caller stays one line.</summary>
    private bool RefuseState(string reason)
    {
        _stateRefusal = reason;
        ActionStatusText = reason;
        return false;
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

        if (FileDialogs.Show(dialog))
        {
            SaveScreenshotToFile(dialog.FileName);
            ActionStatusText = _localizationService.Format("Emulator_ScreenshotSavedFormat", Path.GetFileName(dialog.FileName));
        }
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!TryComposeScreenshot(out uint[] pixels, out int width, out int height))
        {
            return false;
        }

        return PngFrameExporter.SaveBgra32(filePath, pixels, width, height);
    }

    protected override IWavRecordingSession? WavSession => _session;

    protected override (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => (
        _localizationService.GetString("Emulator_WavTitle"),
        string.Create(CultureInfo.InvariantCulture, $"c64-sid-{DateTime.Now:yyyyMMdd-HHmmss}.wav"),
        SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
        "WAV Audio (*.wav)|*.wav");

    protected override void OnWavStarted(string filePath) =>
        ActionStatusText = _localizationService.Format("Emulator_WavRecordingFormat", Path.GetFileName(filePath));

    protected override void OnWavStopped(string? filePath)
    {
        if (filePath is not null)
        {
            ActionStatusText = _localizationService.Format("Emulator_WavSavedFormat", Path.GetFileName(filePath));
        }
    }

    // The C64 used to let the exception escape; the file error is now reported like the other machines do.
    protected override void OnWavFailed(Exception exception, string filePath) =>
        ActionStatusText = _localizationService.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath));

    // The C64 pixels are square: the picture is not stretched to the 4:3 shape of a CRT.
    protected override bool HasSquarePixels => true;

    protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height) =>
        _session.TryCopyPublishedFrame(ref version, ref destination, out width, out height);

    protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height) =>
        _session.TryGetLatestFrame(out pixels, out width, out height);

    // Phosphor is applied at once; blending is redrawn through the dispatcher, as it always was.
    protected override void OnDisplayOptionChanged(string propertyName)
    {
        if (_isSyncing)
        {
            return;
        }

        if (propertyName == nameof(PhosphorMode))
        {
            InvalidateFrame();
            PresentFrame();
        }
        else if (propertyName == nameof(EnableFrameBlending))
        {
            InvalidateFrame();
            DispatchUi(PresentFrame);
        }
        else if (ChangesPicture(propertyName))
        {
            InvalidateFrame();
            DispatchUi(PresentFrame);
        }
    }

    public void SendTextInput(string text) => _ = _session.TypeAscii(text);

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

    public override bool PowerOn()
    {
        if (!PrepareConfiguration()) return false;
        StopLoop();
        return base.PowerOn();
    }

    public override bool Start()
    {
        // The first start can come without the view (start page menu, MCP): it needs the same boot as opening it.
        if (IsPoweredOn && !IsLoopActive && HasPresentTimer)
        {
            PrepareBoot(!_hasBootedOnce);
        }

        return base.Start();
    }

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override void OnPoweringOn()
    {
        DiscardScreen();
        _hasBootedOnce = false;
        IsBooting = true;
        BootProgressPercent = 0;

        _session.Reset();

        if (HasPresentTimer)
        {
            PrepareBoot(bootRequired: true);
        }
    }

    protected override void OnPoweredOff()
    {
        _session.PowerOffNetworkDevices();
        ClearPicture();
        _hasBootedOnce = false;
        IsBooting = false;
        BootProgressPercent = 0;
    }

    public bool InsertDisk(string filePath, int driveIndex = 0) => Drive1541.LoadDiskFromPath(filePath);

    public string? ProgramDiskError { get; private set; }

    public bool InsertProgramDisk(string name, ReadOnlyMemory<byte> prg)
    {
        bool ok = Drive1541.LoadProgram(name, prg.ToArray());
        ProgramDiskError = ok ? null : Loc.GetString("Media_ProgramMountFailed");
        return ok;
    }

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
        return _session.TypeAscii(text);
    }

    public bool Reset()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        ResetFrameHistory();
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

    /// <summary>The boot splash of a boot that is about to start. Does nothing while the loop runs, as the old thread start did.</summary>
    private void PrepareBoot(bool bootRequired)
    {
        if (IsLoopActive)
        {
            return;
        }

        _bootRequired = bootRequired;
        if (bootRequired)
        {
            IsBooting = true;
            BootProgressPercent = 5;
        }
    }

    protected override string LoopThreadName => "C64-EmulatorLoop";

    protected override double FramePeriodSeconds
    {
        get
        {
            // Exact hardware frame period: PAL 19656/985248 s (50.1245 Hz), NTSC 17095/1022727 s (59.8261 Hz)
            C64RegionTiming timing = C64RegionTiming.For(_session.Region == TvStandard.Ntsc);
            return (double)timing.FrameCycles / timing.ClockHz;
        }
    }

    protected override bool PrepareLoop(CancellationToken cancellationToken)
    {
        _session.EnsureInitialized();
        string romBadge = _session.UsingRealRoms
            ? $"ROM: {_session.RomSourceDescription}"
            : "ROM: Built-in Test";
        DispatchUi(() => RomBadgeText = romBadge);

        if (_bootRequired)
        {
            // Run fast unthrottled boot burst off the UI thread so READY. appears quickly behind the splash screen
            for (int i = 1; i <= BootFrameCount && !cancellationToken.IsCancellationRequested; i++)
            {
                _session.StepFrame();
                if ((i & 7) == 0 || i == BootFrameCount)
                {
                    double pct = Math.Min(100.0, i * 100.0 / BootFrameCount);
                    DispatchUi(() => BootProgressPercent = pct);
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            _session.StepAndPublishFrame();
            _hasBootedOnce = true;
            DispatchUi(() =>
            {
                BootProgressPercent = 100;
                IsBooting = false;
            });
        }

        return true;
    }

    protected override bool StepLoopFrame() => _session.StepAndPublishFrame();

    protected override void OnBreakpointHit()
    {
        SetAudioPaused(true);
        DispatchUi(() =>
        {
            IsRunning = false;
            ShowDebugger = true;
            Debugger.Refresh();
            ActionStatusText = _localizationService.GetString("Emulator_BreakpointHitStatus");
        });
    }

    protected override void OnPresentTick()
    {
        Serial.Refresh();
        if (IsDisposed || !IsPoweredOn)
        {
            return;
        }

        if (IsRunRequested && !IsBooting)
        {
            Controller.PollAndApply();
        }

        PresentFrame();

        RefreshPeripherals();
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

            C64RegionTiming timing = C64RegionTiming.For(SelectedRegion == TvStandard.Ntsc);
            double nominalFps = (double)timing.ClockHz / timing.FrameCycles;
            double speedPct = nominalFps > 0 ? fps / nominalFps * 100.0 : 0;
            string std = SelectedRegion == TvStandard.Ntsc ? "NTSC" : "PAL";
            string modeSuffix = IsUnlimited ? " MAX" : string.Empty;
            TelemetryText = string.Create(CultureInfo.InvariantCulture, $"{std} • {fps:F1} FPS ({speedPct:F0}%{modeSuffix}) • {_session.TotalCycles / 1_000_000.0:F1}M cyc");
        }
    }

    private void RefreshPeripherals()
    {
        Datassette.RefreshState();
        CartridgeSlot.RefreshState();
        Drive1541.RefreshState();
        OnPropertyChanged(nameof(WiC64StatusText));
        OnPropertyChanged(nameof(RrNetStatusText));
        OnPropertyChanged(nameof(IsRrNetAttached));
        OnPropertyChanged(nameof(CanAttachRrNet));
        OnPropertyChanged(nameof(PrinterStatusText));
        PrinterPanel.Refresh();
        Printout.Refresh();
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
        OnPropertyChanged(nameof(ConfigurationSummaryText));
        _onScreenKeyboard.RefreshLegends();
        RefreshPeripherals();
        if (ShowDebugger && (++_debuggerRefreshDivider % 6 == 0))
        {
            Debugger.Refresh();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session.PrinterChanged -= OnSessionPrinterChanged;
            PrinterPanel.Dispose();
        }
        Serial.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnDisposing()
    {
        _session.StopWavRecording();
        _audioPlayer.Dispose();
        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
