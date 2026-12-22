using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping.Tests;

/// <summary>T17 stage C: the small edits behind machine_configure place/jumper/attach and the expansion bridge of the PC module.</summary>
public sealed class ConfigurationEditsTests
{
    private static readonly ConfigurationCatalog Catalog = PcModuleConfigurations.Catalog;

    private static MachineConfiguration Basic() => PcModuleConfigurations.FindBasic("pc5160-cga")!;

    [Fact]
    public void Place_TakesTheFirstFreeSlotThatFits_AndRefusesWhenThereIsNone()
    {
        MachineConfiguration config = Basic();
        string? first = ConfigurationEdits.Place(Catalog, config, CardIds.AdLib).Configuration!.Find(CardIds.AdLib)!.SlotId;

        Assert.Equal("slot3", first); // the basic preset holds a video card and a floppy controller
        Assert.Equal("already-present", ConfigurationEdits.Place(Catalog, ConfigurationEdits.Place(Catalog, config, CardIds.AdLib).Configuration!, CardIds.AdLib).Error);

        MachineConfiguration full = config with { Components = [.. config.Components, .. Enumerable.Range(3, 6).Select(n => new PlacedComponent($"filler{n}", $"slot{n}"))] };
        Assert.Equal("no-free-slot", ConfigurationEdits.Place(Catalog, full, CardIds.AdLib).Error);
    }

    [Fact]
    public void Place_ChecksSlotAndBoard()
    {
        MachineConfiguration config = Basic();

        Assert.Equal("unknown-slot", ConfigurationEdits.Place(Catalog, config, CardIds.AdLib, "slot99").Error);
        Assert.Equal("slot-occupied", ConfigurationEdits.Place(Catalog, config, CardIds.AdLib, "slot1").Error);
        Assert.Equal("unknown-card", ConfigurationEdits.Place(Catalog, config, "nothing").Error);
        Assert.Equal("wrong-board", ConfigurationEdits.Place(Catalog, PcModuleConfigurations.FindBasic("pc5170-ega")!, CardIds.Hdc).Error);
    }

    [Fact]
    public void Jumper_AcceptsAnOptionByTextOrNumber_AndRefusesOthers()
    {
        MachineConfiguration withSerial = ConfigurationEdits.Place(Catalog, Basic(), CardIds.Serial).Configuration!;

        MachineConfiguration byText = ConfigurationEdits.SetJumper(Catalog, withSerial, CardIds.Serial, null, "port", "0x2F8").Configuration!;
        MachineConfiguration byNumber = ConfigurationEdits.SetJumper(Catalog, withSerial, CardIds.Serial, null, "port", "760").Configuration!;

        Assert.Equal("0x2F8", byText.Find(CardIds.Serial)!.Settings!["port"]);
        Assert.Equal("0x2F8", byNumber.Find(CardIds.Serial)!.Settings!["port"]);
        Assert.Equal("jumper-value", ConfigurationEdits.SetJumper(Catalog, withSerial, CardIds.Serial, null, "port", "0x999").Error);
        Assert.Equal("unknown-jumper", ConfigurationEdits.SetJumper(Catalog, withSerial, CardIds.Serial, null, "irq", "4").Error);
    }

    [Fact]
    public void AttachAndDetach_UseTheCatalogRules()
    {
        MachineConfiguration withSerial = ConfigurationEdits.Place(Catalog, Basic(), CardIds.Serial).Configuration!;

        MachineConfiguration attached = ConfigurationEdits.Attach(Catalog, withSerial, CardIds.Serial, null, "port", AttachmentIds.SerialMouse).Configuration!;
        Assert.Equal(AttachmentIds.SerialMouse, attached.Find(CardIds.Serial)!.Attachments!["port"].AttachmentId);
        Assert.Equal("device-not-allowed", ConfigurationEdits.Attach(Catalog, withSerial, CardIds.Serial, null, "port", AttachmentIds.ParallelCovox).Error);
        Assert.Equal("unknown-point", ConfigurationEdits.Attach(Catalog, withSerial, CardIds.Serial, null, "nope", AttachmentIds.SerialMouse).Error);
        Assert.Null(ConfigurationEdits.Detach(attached, CardIds.Serial, null, "port").Configuration!.Find(CardIds.Serial)!.Attachments);
    }

    [Fact]
    public void Remove_RefusesWhatIsBuiltIntoTheBoard()
    {
        MachineConfiguration ps2 = PcPresets.All.First(item => item.Id.StartsWith("ibm-ps2-30", StringComparison.Ordinal));

        Assert.Equal("built-in", ConfigurationEdits.Remove(Catalog, ps2, CardIds.PlanarSerial).Error);
        Assert.Equal("not-present", ConfigurationEdits.Remove(Catalog, Basic(), CardIds.AdLib).Error);
    }

    [Fact]
    public void ExpansionBridge_PlacesCardsAndDevices_AndIsAnIdentityWhenAlreadyDone()
    {
        MachineConfiguration config = Basic();

        MachineConfiguration withMouse = PcExpansionConfiguration.Toggle(Catalog, PcExpansionConfiguration.Toggle(Catalog, config, "com1", true).Configuration!, "serial-mouse", true).Configuration!;
        Assert.True(withMouse.Has(CardIds.Serial));
        Assert.True(PcHardwareMapper.ToXt(withMouse, Catalog.Board(withMouse.BoardKey)!).SerialMouse);
        Assert.Same(withMouse, PcExpansionConfiguration.Toggle(Catalog, withMouse, "serial-mouse", true).Configuration);

        MachineConfiguration withGame = PcExpansionConfiguration.Toggle(Catalog, config, "game-joystick", true).Configuration!;
        Assert.True(PcHardwareMapper.ToXt(withGame, Catalog.Board(withGame.BoardKey)!).GameJoystick);
        Assert.Equal("built-in", PcExpansionConfiguration.Toggle(Catalog, withGame, "com1", false).Error);
        Assert.Equal("Pc_Unavailable_BuiltIn", PcExpansionConfiguration.UnavailableKey(Catalog, withGame, "com1", false));
    }

    [Fact]
    public void ExpansionBridge_RefusesAChangeThatAddsAnError()
    {
        MachineConfiguration withCom1 = PcExpansionConfiguration.Toggle(Catalog, Basic(), "com1", true).Configuration!;

        // The multi-I/O card (the game port lives on it) would answer at COM1's ports as well: the validator says io-overlap.
        EditResult edit = PcExpansionConfiguration.Toggle(Catalog, withCom1, "game-joystick", true);

        Assert.False(edit.Ok);
        Assert.Equal("conflict", edit.Error);
        Assert.Equal("Pc_Unavailable_Conflict", PcExpansionConfiguration.KeyFor(edit.Error!));
    }

    [Fact]
    public void Board_AcceptsOnlyTheBoardsRamAndClock_AndParametersOnlyFromTheirOptions()
    {
        MachineConfiguration config = Basic();
        BoardSpec board = Catalog.Board(config.BoardKey)!;
        int ram = board.RamKb[^1];

        Assert.Equal(ram, ConfigurationEdits.SetParameter(Catalog, config, "ram", ram.ToString(System.Globalization.CultureInfo.InvariantCulture)).Configuration!.NumberParameter("ram"));
        Assert.Equal("parameter-value", ConfigurationEdits.SetParameter(Catalog, config, "ram", "3").Error);
        Assert.Equal("parameter-value", ConfigurationEdits.SetParameter(Catalog, config, "clock", "1").Error);
        Assert.Equal(board.ClocksHz[0], ConfigurationEdits.SetParameter(Catalog, config, "clock", board.ClocksHz[0].ToString(System.Globalization.CultureInfo.InvariantCulture)).Configuration!.NumberParameter("clock"));

        ParameterSpec cpu = board.ParameterList.First(item => item.Key == "cpu");
        Assert.Equal(cpu.Options[0].Value, ConfigurationEdits.SetParameter(Catalog, config, "cpu", cpu.Options[0].Value).Configuration!.Parameter("cpu"));
        Assert.Equal("parameter-value", ConfigurationEdits.SetParameter(Catalog, config, "cpu", "z80").Error);
        Assert.Equal("unknown-parameter", ConfigurationEdits.SetParameter(Catalog, config, "nope", "x").Error);
    }
}
