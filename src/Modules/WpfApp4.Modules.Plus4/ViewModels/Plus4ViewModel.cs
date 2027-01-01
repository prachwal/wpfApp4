using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Modules.Plus4.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Plus/4, C16 and C116 screen: the shared Commodore screen.</summary>
public sealed class Plus4ViewModel : CbmHomeViewModel, IEmulatorPortsController
{
    private readonly Plus4EmulatorSession _session;

    public Plus4ViewModel(
        Plus4EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepad = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, gamepad, "plus4", "Plus4", serialDevices, fullscreenService, printoutFullScreenService)
    {
        _session = session;
        CompleteSetup();
    }

    public override string StateFileExtension => ".p4state";

    public override ConfigurationCatalog Catalog => Plus4Configurations.Catalog;

    protected override MachineConfiguration CurrentConfiguration() => Plus4Configurations.For(_session.SelectedProfileId);

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("iec", "IEC Serial", MachinePortKind.Iec, MachinePortGroup.CommodoreBus, "6-pin DIN (1541 / 1551 / IEC Printer)"),
        new("user-port", "User Port", MachinePortKind.UserPort, MachinePortGroup.SerialParallel, "24-pin edge (6529B / RS-232)", IsAvailable: _session.HasSerialPort),
        new("serial", "Serial (RS-232)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "ACIA 6551 (Plus/4)", IsAvailable: _session.HasSerialPort),
        new("tape", "Cassette (Tape)", MachinePortKind.Tape, MachinePortGroup.CommodoreBus, "7-pin mini-DIN (1531 Datasette)"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "8-pin mini-DIN Control Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "8-pin mini-DIN Control Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "8-pin DIN (Composite / Luminance-Chrominance / Audio) + RF")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.CommodoreBus, "50-pin Expansion / Cartridge Port")
    ];

    protected override bool ApplyConfiguration(MachineConfiguration configuration)
    {
        var preset = Catalog.Presets.FirstOrDefault(item => item.BoardKey == configuration.BoardKey
            && item.Parameter("romSet") == configuration.Parameter("romSet", "pal"));
        return preset is not null && configuration.NumberParameter(MachineConfiguration.RamParameter) == preset.NumberParameter(MachineConfiguration.RamParameter)
            && (configuration.NumberParameter(MachineConfiguration.ClockParameter) is null || configuration.NumberParameter(MachineConfiguration.ClockParameter) == preset.NumberParameter(MachineConfiguration.ClockParameter))
            && _session.Configure(preset.Id, 0);
    }

    protected override bool AllowsMultipleCartridgeFiles => true;

    protected override void LoadCartridge(IReadOnlyList<string> filePaths) => _session.InsertCartridge(filePaths);

    protected override IEnumerable<string> MachineNotes =>
        _session is { HasFunctionRoms: true } ? [Loc.GetString("Plus4_FunctionRoms")] : [];
}
