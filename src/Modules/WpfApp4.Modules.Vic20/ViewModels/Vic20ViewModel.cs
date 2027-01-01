using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Modules.Vic20.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>VIC-20 screen: the shared Commodore screen plus RAM blocks and RESTORE.</summary>
public sealed partial class Vic20ViewModel : CbmHomeViewModel, IEmulatorPortsController
{
    private const string RamSettingKey = "vic20.ram";

    private static readonly (string Id, Vic20RamBlocks Block, string NameKey)[] RamExpansions =
    [
        ("ram-0400", Vic20RamBlocks.At0400, "Vic20_Ram0400"),
        ("ram-2000", Vic20RamBlocks.At2000, "Vic20_Ram2000"),
        ("ram-4000", Vic20RamBlocks.At4000, "Vic20_Ram4000"),
        ("ram-a000", Vic20RamBlocks.AtA000, "Vic20_RamA000"),
    ];

    private readonly Vic20EmulatorSession _session;

    public Vic20ViewModel(
        Vic20EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepad = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, gamepad, "vic20", "Vic20", serialDevices, fullscreenService, printoutFullScreenService)
    {
        _session = session;
        if (userSettingsService.Current.MachineProfiles.TryGetValue(RamSettingKey, out string? saved)
            && int.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out int blocks))
        {
            _ = session.SetRamBlocks((Vic20RamBlocks)blocks);
        }

        CompleteSetup();
    }

    public override string StateFileExtension => ".v20state";

    public override ConfigurationCatalog Catalog => Vic20Configurations.Catalog;

    protected override MachineConfiguration CurrentConfiguration() =>
        Vic20Configurations.For(_session.SelectedProfileId, (int)_session.RamBlocks);

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("iec", "IEC Serial", MachinePortKind.Iec, MachinePortGroup.CommodoreBus, "6-pin DIN (VIC-1540 / 1541 / IEC Printer)"),
        new("user-port", "User Port", MachinePortKind.UserPort, MachinePortGroup.SerialParallel, "24-pin edge (RS-232 / parallel)"),
        new("joy1", "Joystick", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Control Port", IsHotPlugSupported: true),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.CommodoreBus, "6-pin edge (1530 Datasette)"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "5-pin DIN (Composite / Audio)")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge-ram", "Cartridge / RAM Expansion Slot", MachinePortKind.Cartridge, MachinePortGroup.CommodoreBus, "44-pin Expansion Port (Cartridge / RAM blocks)")
    ];

    protected override bool ApplyConfiguration(MachineConfiguration configuration)
    {
        string region = configuration.Parameter("romSet", "pal")!;
        var preset = Catalog.Presets.FirstOrDefault(item => item.Id == region);
        if (preset is null || configuration.NumberParameter(MachineConfiguration.RamParameter) != 5
            || (configuration.NumberParameter(MachineConfiguration.ClockParameter) is { } clock && clock != preset.NumberParameter(MachineConfiguration.ClockParameter))) return false;
        var blocks = Vic20Configurations.RamBlocksFor(configuration);
        if (!_session.Configure(region, (int)blocks)) return false;
        SaveRamBlocks(blocks);
        return true;
    }

    public bool HasRam0400
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.At0400);
        set => _ = SetRamBlock(Vic20RamBlocks.At0400, value);
    }

    public bool HasRam2000
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.At2000);
        set => _ = SetRamBlock(Vic20RamBlocks.At2000, value);
    }

    public bool HasRam4000
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.At4000);
        set => _ = SetRamBlock(Vic20RamBlocks.At4000, value);
    }

    public bool HasRamA000
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.AtA000);
        set => _ = SetRamBlock(Vic20RamBlocks.AtA000, value);
    }

    protected override IEnumerable<EmulatorExpansion> HardwareExpansions =>
        RamExpansions.Select(ram => new EmulatorExpansion(
            ram.Id, Loc.GetString(ram.NameKey), true, _session.RamBlocks.HasFlag(ram.Block), null));

    protected override bool SetHardwareAttached(string id, bool attached)
    {
        (string Id, Vic20RamBlocks Block, string NameKey) ram =
            RamExpansions.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        return ram.Id is not null && SetRamBlock(ram.Block, attached);
    }

    protected override void LoadCartridge(IReadOnlyList<string> filePaths) => _session.InsertCartridge(filePaths[0]);

    protected override void OnMachineTick()
    {
        base.OnMachineTick();
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        // A save state or a profile change can bring other RAM blocks.
        OnPropertyChanged(nameof(HasRam0400));
        OnPropertyChanged(nameof(HasRam2000));
        OnPropertyChanged(nameof(HasRam4000));
        OnPropertyChanged(nameof(HasRamA000));
    }

    private bool SetRamBlock(Vic20RamBlocks block, bool attached)
    {
        Vic20RamBlocks blocks = attached ? _session.RamBlocks | block : _session.RamBlocks & ~block;
        if (blocks == _session.RamBlocks)
        {
            return true;
        }

        if (!_session.SetRamBlocks(blocks))
        {
            return false;
        }

        SaveRamBlocks(blocks);
        SynchronizeConfiguration();
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    private void SaveRamBlocks(Vic20RamBlocks blocks)
    {
        _ = Settings.UpdateAsync(settings => settings with
        {
            MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [RamSettingKey] = ((int)blocks).ToString(CultureInfo.InvariantCulture),
            },
        });
    }

    protected override bool PressRestoreKey()
    {
        _session.PressRestore();
        return true;
    }

    [RelayCommand]
    private void Restore() => _session.PressRestore();
}
