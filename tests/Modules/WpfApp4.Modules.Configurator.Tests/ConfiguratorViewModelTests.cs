using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules.Configurator.Services;
using WpfApp4.Modules.Configurator.ViewModels;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Configurator.Tests;

public sealed class ConfiguratorViewModelTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ConfiguratorTests_" + Guid.NewGuid().ToString("N"));
    private readonly ConfigurationCatalog _catalog = TestCatalog.Build();
    private readonly FakeMachines _machines = new();
    private readonly FakeDialogs _dialogs = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private (ConfiguratorViewModel Page, FakeConfigurableMachine Machine, ConfigurationStore Store) Create(params PlacedComponent[] cards)
    {
        FakeConfigurableMachine machine = new(_catalog, TestCatalog.Start(cards));
        _machines.Items.Add(new ConfigurableMachine("fake", "fake", () => (machine, machine)));
        ConfigurationStore store = new(_catalog.Presets, _directory);
        return (new ConfiguratorViewModel(new FakeLocalization(), _machines, _dialogs, store), machine, store);
    }

    [Fact]
    public void SelectsFirstMachine_AndShowsBoardSlotsAndPalette()
    {
        (ConfiguratorViewModel page, _, _) = Create(new PlacedComponent("video", "slot1"));

        page.HasMachine.Should().BeTrue();
        page.BoardName.Should().Be("Test board");
        page.Rows.Select(row => row.CardName).Should().Equal("VID", "Configurator_EmptySlot");
        page.Parameters.Single(p => p.Key == "ram").Selected!.Value.Should().Be("128");
        page.Parameters.Single(p => p.Key == "clock").Selected!.Value.Should().Be("1000");
        page.Palette.Select(item => item.CardId).Should().Equal("video", "serial", "serial2");
        page.Palette[0].AvailabilityText.Should().Be("already-present");
        page.FreeSlotsText.Should().StartWith("Configurator_FreeSlots");
        page.ValidityText.Should().Be("Configurator_Valid");
    }

    [Fact]
    public void NoMachine_ShowsEmptyState()
    {
        ConfiguratorViewModel page = new(new FakeLocalization(), _machines, _dialogs);

        page.HasNoMachine.Should().BeTrue();
        page.Rows.Should().BeEmpty();
        page.HasLibrary.Should().BeFalse();
    }

    [Fact]
    public void AddCard_UsesTheSelectedFreeSlot_ElseTheFirstFreeOne()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create();
        page.SelectedPaletteItem = page.Palette.First(item => item.CardId == "serial");
        page.SelectedRow = page.Rows[1];

        page.AddCardCommand.Execute(null);

        machine.Configuration.Components.Should().ContainSingle(item => item.ComponentId == "serial" && item.SlotId == "slot2");
        page.Rows[1].CardId.Should().Be("serial");

        page.SelectedRow = null;
        page.SelectedPaletteItem = page.Palette.First(item => item.CardId == "video");
        page.AddCardCommand.Execute(null);
        machine.Configuration.Find("video")!.SlotId.Should().Be("slot1");
    }

    [Fact]
    public void AddCard_WhenNothingFits_ShowsTheRefusal_AndChangesNothing()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        page.SelectedPaletteItem = page.Palette.First(item => item.CardId == "video");

        page.AddCardCommand.Execute(null);

        page.MessageIsError.Should().BeTrue();
        page.Message.Should().Contain("already-present");
        machine.Configuration.Components.Should().HaveCount(1);
    }

    [Fact]
    public void RemoveCard_TakesItOut()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        page.SelectedRow = page.Rows[0];

        page.Rows[0].RemoveCommand.Execute(null);

        machine.Configuration.Components.Should().BeEmpty();
        page.Rows.Should().OnlyContain(row => row.IsEmpty);
    }

    [Fact]
    public void ChangingAJumper_EditsTheConfiguration()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        page.SelectedRow = page.Rows[0];
        ConfigJumperViewModel jumper = page.SelectedRow!.Jumpers.Single();
        jumper.Selected!.Value.Should().Be("0x3B0");

        jumper.Selected = jumper.Options.Single(option => option.Value == "0x3D0");

        machine.Configuration.Find("video")!.Settings!["port"].Should().Be("0x3D0");
        page.SelectedRow!.Jumpers.Single().Selected!.Value.Should().Be("0x3D0");
        page.SelectedRow!.ResourcesText.Should().Contain("0x3D0-0x3DF");
    }

    [Fact]
    public void Connector_AttachAndDetach()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("serial", "slot1"));
        page.SelectedRow = page.Rows[0];
        ConfigConnectorViewModel connector = page.SelectedRow!.Connectors.Single();
        connector.Devices.Select(item => item.Value).Should().Equal("", "mouse");

        connector.Selected = connector.Devices[1];
        machine.Configuration.Find("serial")!.Attachments!["com"].AttachmentId.Should().Be("mouse");

        page.SelectedRow!.Connectors.Single().Selected = page.SelectedRow!.Connectors.Single().Devices[0];
        machine.Configuration.Find("serial")!.Attachments.Should().BeNull();
    }

    [Fact]
    public void BoardSettings_RamClockAndParameter()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create();

        page.Parameters.Single(p => p.Key == "ram").Selected = page.Parameters.Single(p => p.Key == "ram").Options.Single(o => o.Value == "64");
        page.Parameters.Single(p => p.Key == "clock").Selected = page.Parameters.Single(p => p.Key == "clock").Options.Single(o => o.Value == "2000");
        page.Parameters.Single(p => p.Key == "cpu").Selected = page.Parameters.Single(p => p.Key == "cpu").Options[1];

        machine.Configuration.NumberParameter("ram").Should().Be(64);
        machine.Configuration.NumberParameter("clock").Should().Be(2000);
        machine.Configuration.Parameter("cpu").Should().Be("b");
    }

    [Fact]
    public void Conflict_IsListedAsAnIssue_AndApplyIsRefusedBeforeTheReset()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("serial", "slot1"), new PlacedComponent("serial2", "slot2"));

        page.Issues.Should().NotBeEmpty();
        page.Issues.Should().Contain(issue => issue.IsError);
        page.ValidityText.Should().StartWith("Configurator_Invalid");

        page.ApplyCommand.Execute(null);

        machine.Resets.Should().Be(0);
        page.MessageIsError.Should().BeTrue();
        page.Message.Should().Contain("has errors");
    }

    [Fact]
    public void Apply_ResetsTheMachine_AndClearsThePendingReset()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        machine.ActiveConfiguration = machine.Configuration;
        page.Parameters.Single(p => p.Key == "ram").Selected = page.Parameters.Single(p => p.Key == "ram").Options.Single(o => o.Value == "64");
        page.ResetPending.Should().BeTrue();

        page.ApplyCommand.Execute(null);

        machine.Resets.Should().Be(1);
        page.ResetPending.Should().BeFalse();
        page.MessageIsError.Should().BeFalse();
        page.Message.Should().Be("Configurator_Applied");
    }

    [Fact]
    public void Apply_ShowsTheMachinesOwnRefusalText()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        machine.ConfigurationRefusal = "The machine cannot build this yet.";

        page.ApplyCommand.Execute(null);

        page.MessageIsError.Should().BeTrue();
        page.Message.Should().Be("The machine cannot build this yet.");
        page.RefusalText.Should().Be("The machine cannot build this yet.");
    }

    [Fact]
    public void Apply_WhenPoweredOff_SaysSo()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        machine.IsPoweredOn = false;

        page.ApplyCommand.Execute(null);

        page.Message.Should().Be("Configurator_AppliedPoweredOff");
        page.StatusText.Should().Be("Configurator_StatusOff");
    }

    [Fact]
    public void Revert_ReturnsToWhatTheMachineWasBuiltFrom()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        machine.ActiveConfiguration = machine.Configuration;
        page.Parameters.Single(p => p.Key == "ram").Selected = page.Parameters.Single(p => p.Key == "ram").Options.Single(o => o.Value == "64");

        page.RevertCommand.Execute(null);

        machine.Configuration.NumberParameter("ram").Should().BeNull();
        page.ResetPending.Should().BeFalse();
    }

    [Fact]
    public void Revert_BeforeTheFirstBuild_ShowsAMessage()
    {
        (ConfiguratorViewModel page, _, _) = Create();

        page.RevertCommand.Execute(null);

        page.MessageIsError.Should().BeTrue();
    }

    [Fact]
    public void ChangeFromOutside_IsShown()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create();

        machine.SetConfiguration(TestCatalog.Start(new PlacedComponent("video", "slot2")).With(64));

        page.Rows[1].CardId.Should().Be("video");
        page.Parameters.Single(p => p.Key == "ram").Selected!.Value.Should().Be("64");
    }

    [Fact]
    public void Library_SaveLoadDelete()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, ConfigurationStore store) = Create(new PlacedComponent("video", "slot1"));
        page.Profiles.Should().ContainSingle(item => item.Id == "preset-one" && item.BuiltIn);

        page.ProfileName = "My setup";
        page.SaveProfileCommand.Execute(null);

        store.Find("my-setup").Should().NotBeNull();
        machine.Configuration.Id.Should().Be("my-setup");
        page.Profiles.Select(item => item.Id).Should().Contain("my-setup");

        page.SelectedProfile = page.Profiles.Single(item => item.Id == "preset-one");
        page.LoadProfileCommand.Execute(null);
        machine.Configuration.Id.Should().Be("preset-one");

        page.SelectedProfile = page.Profiles.Single(item => item.Id == "my-setup");
        page.DeleteProfileCommand.Execute(null);
        store.Find("my-setup").Should().BeNull();
    }

    [Fact]
    public void Library_BuiltInPresetCannotBeDeleted()
    {
        (ConfiguratorViewModel page, _, _) = Create();
        page.SelectedProfile = page.Profiles.Single(item => item.BuiltIn);

        page.DeleteProfileCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void ExportThenImport_RoundTripsAFile()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot2"));
        _ = Directory.CreateDirectory(_directory);
        _dialogs.ExportPath = Path.Combine(_directory, "export.json");
        page.ExportCommand.Execute(null);
        File.Exists(_dialogs.ExportPath).Should().BeTrue();

        machine.SetConfiguration(TestCatalog.Start());
        _dialogs.ImportPath = _dialogs.ExportPath;
        page.ImportCommand.Execute(null);

        machine.Configuration.Find("video")!.SlotId.Should().Be("slot2");
    }

    [Fact]
    public void Import_OfAFileWithAnEscapingPath_IsRefused()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create();
        _ = Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "bad.json");
        File.WriteAllText(path, """{"id":"bad","name":"Bad","boardKey":"b1","components":[],"hardDiskImage":"..\\..\\x"}""");
        _dialogs.ImportPath = path;

        page.ImportCommand.Execute(null);

        page.MessageIsError.Should().BeTrue();
        machine.Configuration.Id.Should().Be("start");
    }

    [Fact]
    public void Import_Cancelled_DoesNothing()
    {
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create();
        _dialogs.ImportPath = null;

        page.ImportCommand.Execute(null);

        page.Message.Should().BeEmpty();
        machine.Configuration.Id.Should().Be("start");
    }

    [Fact]
    public void DesignerEdit_GivesTheSameResultAsTheSharedEdit()
    {
        // The page must not have a path of its own: its result is what ConfigurationEdits (also used by MCP) returns.
        (ConfiguratorViewModel page, FakeConfigurableMachine machine, _) = Create(new PlacedComponent("video", "slot1"));
        MachineConfiguration expected = ConfigurationEdits.Place(_catalog, machine.Configuration, "serial").Configuration!;
        page.SelectedPaletteItem = page.Palette.First(item => item.CardId == "serial");

        page.AddCardCommand.Execute(null);

        ConfigurationFile.Serialize(machine.Configuration).Should().Be(ConfigurationFile.Serialize(expected));
    }

    [Fact]
    public void ModuleDoesNotReferencePcConfigurationAssemblies()
    {
        // ModuleAssemblyLoadContext shares only WpfApp4.Abstractions and WpfApp4.Emu.Abstractions.
        string[] referenced = [.. typeof(ConfiguratorViewModel).Assembly.GetReferencedAssemblies().Select(name => name.Name!)];

        referenced.Should().NotContain(name => name.StartsWith("WpfApp4.Emu.Machines", StringComparison.Ordinal));
        referenced.Should().Contain("WpfApp4.Abstractions");
    }
}

internal static class ConfigurationTestExtensions
{
    public static MachineConfiguration With(this MachineConfiguration configuration, int ramKb) => configuration.WithNumberParameter(MachineConfiguration.RamParameter, ramKb);
}
