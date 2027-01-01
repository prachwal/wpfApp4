using System.Windows.Input;
using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>PET screen: the shared Commodore screen without a cartridge slot and control ports.</summary>
public sealed class PetViewModel : CbmViewModel, IEmulatorPortsController
{
    private readonly PetEmulatorSession _session;

    public PetViewModel(
        PetEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, "pet", "Pet", serialDevices, fullscreenService, printoutFullScreenService)
    {
        _session = session;
        CompleteSetup();
    }

    // The base asks for the text while this class is still being constructed.
    public override string DebuggerButtonText =>
        _session is { Is6809Active: true } ? Loc.GetString("Pet_Debug6809") : base.DebuggerButtonText;

    protected override IEnumerable<string> MachineNotes =>
        _session is { IsSuperPet: true } ? [Loc.GetString("Pet_SuperPetNotes")] : [];

    protected override void OnMachineTick()
    {
        base.OnMachineTick();
        OnPropertyChanged(nameof(DebuggerButtonText));
    }

    public override string StateFileExtension => ".petstate";

    public override ConfigurationCatalog Catalog => PetConfigurations.Catalog;

    protected override MachineConfiguration CurrentConfiguration() => PetConfigurations.ForProfile(_session.SelectedProfileId);

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("ieee488", "IEEE-488", MachinePortKind.Ieee488, MachinePortGroup.CommodoreBus, "24-pin edge (CBM Disk / Printer)"),
        new("user-port", "User Port", MachinePortKind.UserPort, MachinePortGroup.CommodoreBus, "24-pin edge (Parallel / CB2 Sound)"),
        new("cassette-1", "Cassette #1", MachinePortKind.Tape, MachinePortGroup.CommodoreBus, "6-pin edge (Datasette #1)"),
        new("cassette-2", "Cassette #2", MachinePortKind.Tape, MachinePortGroup.CommodoreBus, "6-pin edge (Datasette #2)"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "Built-in CRT / Composite + Piezo/CB2 Speaker")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Connector", MachinePortKind.ExpansionSlot, MachinePortGroup.CommodoreBus,
            _session.IsSuperPet ? "System Bus / SuperPET 6809 & ACIA 6551" : "System Memory / I/O Expansion Bus")
    ];

    protected override bool ApplyConfiguration(MachineConfiguration configuration)
    {
        var preset = Catalog.Presets.FirstOrDefault(item => item.BoardKey == configuration.BoardKey
            && item.NumberParameter(MachineConfiguration.RamParameter) == configuration.NumberParameter(MachineConfiguration.RamParameter)
            && item.Parameter("romSet") == configuration.Parameter("romSet", Catalog.Board(configuration.BoardKey)!.ParameterList.Single(parameter => parameter.Key == "romSet").Default)
            && item.Parameter("startupCpu") == configuration.Parameter("startupCpu", configuration.BoardKey == "superpet-sp9000" ? "6809" : null));
        return preset is not null && (configuration.NumberParameter(MachineConfiguration.ClockParameter) is null || configuration.NumberParameter(MachineConfiguration.ClockParameter) == 1_000_000)
            && _session.Configure(preset.Id, 0);
    }

    protected override string DiskFilterKey => "Pet_DiskFilter";

    // The PET has no function keys, CTRL or C=, so only Home and Delete are taken from the host; Tab keeps moving focus.
    public override bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        // In microAPL the arrow characters are APL symbols, so the host's cursor keys have to go in as cursor keys.
        if (modifiers == ModifierKeys.None && _session.IsAplActive
            && key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            _ = SendText("{" + key.ToString().ToUpperInvariant() + "}");
            return true;
        }

        return key is Key.Home or Key.Delete && base.HandleKeyDown(key, modifiers);
    }
}
