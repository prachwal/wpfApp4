using System.ComponentModel;
using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class MachineConfigurationEditorViewModelTests
{
    private static readonly ResourceSpec Com1 = new([new IoRange(0x3F8, 0x3FF)], 4);

    private static ConfigurationCatalog BuildCatalog() => new("test",
        [
            new BoardSpec("b1", "Test Board",
                [new SlotSpec("slot1", SlotBus.Isa8, "Slot 1"), new SlotSpec("slot2", SlotBus.Isa16, "Slot 2")],
                [64, 128], 128, [1000, 2000], 1000,
                Parameters: [new ParameterSpec("cpu", "Param_Cpu", ParameterKind.Model, [new("a", "Opt_A"), new("b", "Opt_B")], "a")]),
        ],
        [
            new ComponentDescriptor("video", ComponentCategory.Video, "VID", "Card_Video", "Card_Video_Desc", SlotBus.Isa8, "video", ["b1"], [],
                Jumpers: [new JumperSpec("port", "Jumper_Port", [new JumperOption("0x3B0", "3B0", new ResourceSpec([new IoRange(0x3B0, 0x3BF)])), new JumperOption("0x3D0", "3D0", new ResourceSpec([new IoRange(0x3D0, 0x3DF)]))], "0x3B0")]),
            new ComponentDescriptor("serial", ComponentCategory.Serial, "SER", "Card_Serial", "Card_Serial_Desc", SlotBus.Isa8, null, ["b1"], [],
                AttachmentPoints: [new AttachmentPointSpec("com", AttachmentKinds.Serial, "COM")], Resources: Com1),
            new ComponentDescriptor("serial2", ComponentCategory.Serial, "SER2", "Card_Serial2", "Card_Serial2_Desc", SlotBus.Isa8, null, ["b1"], [], Resources: Com1),
        ],
        [new AttachmentDescriptor("mouse", AttachmentKinds.Serial, "MOU", "Dev_Mouse", "Dev_Mouse_Desc", [])],
        [new MachineConfiguration("preset-one", "Preset one", "b1", [new PlacedComponent("video", "slot1")], BuiltIn: true)]);

    private static FakeController CreateController(ConfigurationCatalog catalog, params PlacedComponent[] components)
    {
        MachineConfiguration config = new("start", "Start", "b1", components, BuiltIn: true);
        return new FakeController(catalog, config) { ActiveConfiguration = config };
    }

    [Fact]
    public void RomChoicesShowAvailabilityAndMissingFiles()
    {
        RomSetSpec available = new("ok", "Available", null, []);
        RomSetSpec missing = new("missing", "Missing", null, [new("system", ["test/system.rom"])]);
        var catalog = BuildCatalog();
        catalog = catalog with { Boards = [catalog.Boards[0] with
        {
            Parameters = [new("romSet", "ROM", ParameterKind.RomSet, [], "ok")], RomSets = [available, missing]
        }] };
        var controller = CreateController(catalog);
        controller.RomSets = new TestRomSets(available, missing);
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        editor.Attach(controller, controller);
        var parameter = editor.BoardParameters.Single(item => item.Key == "romSet");
        Assert.Equal("✓ Available", parameter.Options[0].Label);
        Assert.Equal("✗ Missing", parameter.Options[1].Label);
        Assert.Contains("test/system.rom", parameter.Options[1].Detail, StringComparison.Ordinal);
    }

    private sealed class TestRomSets(RomSetSpec available, RomSetSpec missing) : IRomSetCatalog
    {
        public IReadOnlyList<RomSetStatus> Status(string boardKey) => [new(available, true, []), new(missing, false, ["system"])];
        public RomSetStatus? Check(string boardKey, string romSetId) => Status(boardKey).FirstOrDefault(s => s.Spec.Id == romSetId);
    }

    [Fact]
    public void CoprocessorLabel_FollowsTheBoardProcessor()
    {
        ConfigurationCatalog catalog = BuildCatalog();
        catalog = catalog with
        {
            Boards = [catalog.Boards[0] with
            {
                Parameters = [new("cpu", "Param_Cpu", ParameterKind.Model,
                    [new("80386", "386"), new("80286", "286")], "80386")],
            }],
            Components = [.. catalog.Components, new("coprocessor", ComponentCategory.Coprocessor, "8087",
                "Card_Fpu", "Card_Fpu_Desc", null, null, ["b1"], [], OriginalName: "Coprocessor")],
        };
        FakeController controller = CreateController(catalog, new PlacedComponent("coprocessor"));
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        editor.Attach(controller, controller);

        Assert.Equal("Coprocessor (80387)", editor.Rows.Single(row => row.CardId == "coprocessor").CardName);
        ConfigParameterViewModel cpu = editor.BoardParameters.Single(item => item.Key == "cpu");
        cpu.Selected = cpu.Options.Single(option => option.Value == "80286");
        Assert.Equal("Coprocessor (80287)", editor.Rows.Single(row => row.CardId == "coprocessor").CardName);
    }

    [Fact]
    public void Attach_LoadsSlotsParametersPaletteAndIssues()
    {
        ConfigurationCatalog catalog = BuildCatalog();
        FakeController controller = CreateController(catalog, new PlacedComponent("video", "slot1"));
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());

        editor.Attach(controller, controller);

        Assert.True(editor.HasMachine);
        Assert.Equal("Test Board", editor.BoardName);
        Assert.Equal("Start", editor.ConfigurationName);
        Assert.Equal(["64", "128"], editor.BoardParameters.Single(item => item.Key == "ram").Options.Select(item => item.Value));
        Assert.Equal(["1000", "2000"], editor.BoardParameters.Single(item => item.Key == "clock").Options.Select(item => item.Value));
        Assert.Equal("a", editor.BoardParameters.Single(item => item.Key == "cpu").Selected?.Value);
        Assert.Equal(2, editor.Rows.Count);
        Assert.Equal("video", editor.Rows[0].CardId);
        Assert.Null(editor.Rows[1].CardId);
        Assert.True(editor.Rows[1].IsEmpty);
        Assert.Equal(3, editor.Palette.Count);
        Assert.Empty(editor.Issues);
        Assert.True(editor.IsValid);
        Assert.False(editor.ResetPending);
    }

    [Fact]
    public void EditingParameterAndCard_SetsResetPending_AndRevertClearsWithoutReset()
    {
        ConfigurationCatalog catalog = BuildCatalog();
        FakeController controller = CreateController(catalog, new PlacedComponent("video", "slot1"));
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        editor.Attach(controller, controller);

        ConfigParameterViewModel cpuParam = editor.BoardParameters.Single(item => item.Key == "cpu");
        cpuParam.Selected = cpuParam.Options.Single(o => o.Value == "b");

        Assert.True(editor.ResetPending);
        Assert.Equal("b", controller.Configuration.Parameter("cpu"));
        Assert.Equal(0, controller.Resets);

        editor.RevertCommand.Execute(null);

        Assert.False(editor.ResetPending);
        Assert.Equal("a", controller.Configuration.Parameter("cpu", "a"));
        Assert.Equal(0, controller.Resets);
    }

    [Fact]
    public void ConflictingCards_PopulateIssuesAndHasConflict_AndApplyRefusesReset()
    {
        ConfigurationCatalog catalog = BuildCatalog();
        FakeController controller = CreateController(catalog, new PlacedComponent("video", "slot1"));
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        editor.Attach(controller, controller);

        // Place first serial card cleanly.
        editor.SelectedPaletteItem = editor.Palette.Single(p => p.CardId == "serial");
        editor.AddCardCommand.Execute(null);
        Assert.True(editor.IsValid);

        // Directly inject a conflicting card into configuration and notify editor.
        EditResult addedConflict = ConfigurationEdits.Place(catalog, controller.Configuration, "serial2");
        if (!addedConflict.Ok)
        {
            controller.SetConfiguration(controller.Configuration with
            {
                Components = [.. controller.Configuration.Components, new PlacedComponent("serial2", "slot2")],
            });
        }
        else
        {
            controller.SetConfiguration(addedConflict.Configuration!);
        }

        Assert.False(editor.IsValid);
        Assert.NotEmpty(editor.Issues);
        Assert.Contains(editor.Issues, i => i.IsError);

        string? refusedId = null;
        string? refusedReason = null;
        editor.ConfigurationApplyRefused += (id, reason) =>
        {
            refusedId = id;
            refusedReason = reason;
        };

        editor.ApplyCommand.Execute(null);

        Assert.Equal(0, controller.Resets);
        Assert.True(editor.MessageIsError);
        Assert.Equal("start", refusedId);
        Assert.False(string.IsNullOrEmpty(refusedReason));
    }

    [Fact]
    public void Apply_WhenValid_ResetsMachineAndClearsResetPending()
    {
        ConfigurationCatalog catalog = BuildCatalog();
        FakeController controller = CreateController(catalog, new PlacedComponent("video", "slot1"));
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        editor.Attach(controller, controller);

        editor.SelectedPaletteItem = editor.Palette.Single(p => p.CardId == "serial");
        editor.AddCardCommand.Execute(null);
        Assert.True(editor.ResetPending);

        string? appliedId = null;
        editor.ConfigurationApplied += id => appliedId = id;

        editor.ApplyCommand.Execute(null);

        Assert.Equal(1, controller.Resets);
        Assert.False(editor.ResetPending);
        Assert.False(editor.MessageIsError);
        Assert.Equal("start", appliedId);
    }

    [Fact]
    public void ApplyPreset_LoadsPresetConfigurationAndAppliesIt()
    {
        ConfigurationCatalog catalog = BuildCatalog();
        FakeController controller = CreateController(catalog, new PlacedComponent("video", "slot1"), new PlacedComponent("serial", "slot2"));
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        editor.Attach(controller, controller);

        WpfApp4.ViewModels.ConfigChoice presetChoice = Assert.Single(editor.Presets);
        Assert.Equal("preset-one", presetChoice.Value);
        Assert.Equal("Preset one", presetChoice.Label);

        editor.SelectedPreset = presetChoice;
        Assert.True(editor.ApplyPresetCommand.CanExecute(null));

        editor.ApplyPresetCommand.Execute(null);

        Assert.Equal(1, controller.Resets);
        Assert.Equal("preset-one", controller.Configuration.Id);
        Assert.Single(controller.Configuration.Components);
        Assert.False(editor.ResetPending);
        Assert.False(editor.MessageIsError);
    }

    [Fact]
    public void HasSlots_IsFalseForParameterOnlyCatalog_AndTrueForSlottedCatalog()
    {
        ConfigurationCatalog parameterOnly = new("param-only",
            [new BoardSpec("b1", "Simple Board", [], [64, 128], 64, [], 0,
                Parameters: [new ParameterSpec("mode", "Param_Mode", ParameterKind.Model, [new("a", "A")], "a", Group: ParameterGroup.Video)])],
            [],
            [],
            [new MachineConfiguration("default", "Default", "b1", [], BuiltIn: true)]);

        FakeController paramController = CreateController(parameterOnly);
        using MachineConfigurationEditorViewModel editor = new(new StubLoc());
        List<string?> changed = [];
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        editor.Attach(paramController, paramController);
        Assert.False(editor.HasSlots);
        Assert.NotEmpty(editor.ParameterGroups);
        Assert.Contains(nameof(MachineConfigurationEditorViewModel.HasSlots), changed);

        FakeController slottedController = CreateController(BuildCatalog(), new PlacedComponent("video", "slot1"));
        editor.Attach(slottedController, slottedController);
        Assert.True(editor.HasSlots);
    }

    private sealed class StubLoc : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    private sealed class FakeController : IEmulatorRuntimeController, IEmulatorConfigurationController, INotifyPropertyChanged
    {
        public FakeController(ConfigurationCatalog catalog, MachineConfiguration configuration)
        {
            Catalog = catalog;
            Configuration = configuration;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        public ConfigurationCatalog Catalog { get; }
        public IRomSetCatalog? RomSets { get; set; }
        public MachineConfiguration Configuration { get; private set; }
        public MachineConfiguration? ActiveConfiguration { get; set; }
        public string? ConfigurationRefusal { get; set; }
        public int Resets { get; private set; }
        public string MachineId => "test";
        public bool IsPoweredOn => true;
        public bool IsRunning => true;

        public bool SetConfiguration(MachineConfiguration configuration)
        {
            Configuration = configuration;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Configuration)));
            return true;
        }

        public bool Reset()
        {
            Resets++;
            ActiveConfiguration = Configuration;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActiveConfiguration)));
            return true;
        }

        public EmulatorRuntimeStatus GetStatus() => new("test", "Test", true, null, null, null, null, true);
        public bool PowerOn() => true;
        public bool PowerOff() => true;
        public bool Start() => true;
        public bool Stop() => true;
        public bool InsertDisk(string filePath, int driveIndex = 0) => false;
        public bool EjectDisk(int driveIndex = 0) => false;
        public bool LoadTape(string filePath) => false;
        public bool TapeControl(string action) => false;
        public bool SendText(string text) => false;
    }
}
