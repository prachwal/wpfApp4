using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Configuration;
using WpfApp4.Emu.ChipDemos;
using WpfApp4.Modules.ChipDemos.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.ChipDemos.Tests;

public sealed class ChipDemosViewModelTests : IDisposable
{
    private const string PitModes = "pit8253.modes";
    private const string Speaker = "pit8253.speaker";

    private readonly FakeUserSettings _settings = new();
    private readonly List<ChipDemosViewModel> _viewModels = [];

    public void Dispose()
    {
        foreach (ChipDemosViewModel viewModel in _viewModels)
        {
            viewModel.Dispose();
        }
    }

    private ChipDemosViewModel Create()
    {
        ChipDemosViewModel viewModel = new(new FakeLocalization(), _settings, NullLogger<ChipDemosViewModel>.Instance);
        _viewModels.Add(viewModel);
        return viewModel;
    }

    /// <summary>Queued work runs on the thread pool in tests; wait until the queue is empty.</summary>
    private static async Task WaitIdleAsync(ChipDemosViewModel viewModel)
    {
        for (int i = 0; i < 1000 && viewModel.IsBusy; i++)
        {
            await Task.Delay(10);
        }

        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public void Catalog_ListsTheStageOneDemosAndTheRegisterTesters()
    {
        ChipDemosViewModel viewModel = Create();

        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(new[] { PitModes, Speaker, "ppi8255.ports", "via6522.timers", "pia6820.control-lines" });
        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(id => id.StartsWith("regs.", StringComparison.Ordinal));
        viewModel.Catalog.Single(demo => demo.Id == Speaker).Parameters.Should().Contain(parameter => parameter.Key == "frequencyHz" && parameter.Kind == "Number");
    }

    [Fact]
    public void Catalog_ListsThePcFamilyWithoutUiChanges()
    {
        // Lista powstaje z ChipDemoCatalog.CreateAll(), więc nowe demonstracje rodziny IBM PC pojawiają się bez zmian w widoku.
        ChipDemosViewModel viewModel = Create();
        string[] pcIds = ["pic8259.irq-chain", "pic.cascade", "dma8237.transfers", "dma.16bit", "uart8250.loopback", "kbc.8042", "cmos.mc146818", "fdc765.commands", "crtc6545.timing", "covox.dac", "sb.dsp-dma", "regs.pic8259", "regs.dma8237", "regs.uart8250", "regs.kbc8042", "regs.cmos146818"];

        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(pcIds);
        viewModel.Catalog.Count.Should().Be(ChipDemoCatalog.CreateAll().Count);
    }

    [Fact]
    public void Catalog_ListsAyAndOpl2WithoutUiChanges()
    {
        // Demonstracje AY-3-8910 i AdLib OPL2 (etap 3b) pojawiają się z ChipDemoCatalog.CreateAll() bez zmian w widoku.
        ChipDemosViewModel viewModel = Create();
        string[] ayOplIds = ["ay8910.tones", "ay8910.envelopes", "ay8910.tune", "opl2.voices", "regs.ay8910", "regs.opl2"];

        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(ayOplIds);
        viewModel.Catalog.Count.Should().Be(ChipDemoCatalog.CreateAll().Count);
    }

    [Fact]
    public void Catalog_ListsC64FamilyWithoutUiChanges()
    {
        // Demonstracje CIA, VIC-II, SID, VIA/PIA (link), 6809 i PET CRTC (etap 3c) pojawiają się z ChipDemoCatalog.CreateAll() bez zmian w widoku.
        ChipDemosViewModel viewModel = Create();
        string[] c64Ids = ["cia6526.timers", "cia6526.tod", "cia6526.serial", "cia6526.joystick", "vic2.raster", "vic2.sprites", "vic2.modes", "sid.voices", "sid.filter", "sid.digi", "sid.pots", "via6522.shift-handshake", "pia6820.link", "cpu.6809.alu", "pet.crtc80", "regs.cia6526", "regs.vic2", "regs.sid"];

        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(c64Ids);
        viewModel.Catalog.Count.Should().Be(ChipDemoCatalog.CreateAll().Count);
    }

    [Fact]
    public void Catalog_ListsAtariFamilyWithoutUiChanges()
    {
        // Demonstracje ANTIC, GTIA, POKEY i POKEY audio (etap 3d) pojawiają się z ChipDemoCatalog.CreateAll() bez zmian w widoku.
        ChipDemosViewModel viewModel = Create();
        string[] atariIds = ["atari.antic", "atari.gtia", "atari.pokey", "atari.pokey.audio", "regs.antic", "regs.gtia", "regs.pokey"];

        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(atariIds);
        viewModel.Catalog.Count.Should().Be(ChipDemoCatalog.CreateAll().Count);
    }

    [Fact]
    public async Task Check_RunsTheVerdictOnce_AndKeepsIt()
    {
        ChipDemosViewModel viewModel = Create();

        viewModel.Run(PitModes, null, "auto");
        await WaitIdleAsync(viewModel);

        ChipDemoVerdictInfo? verdict = viewModel.GetResult(PitModes);
        verdict.Should().NotBeNull();
        verdict!.Error.Should().BeNull();
        verdict.Checks.Should().NotBeEmpty();
        verdict.Status.Should().Be("Passed");
        viewModel.GetStatus(0).Running.Should().BeFalse();
    }

    [Fact]
    public async Task InteractiveRun_RunsUntilStop()
    {
        ChipDemosViewModel viewModel = Create();

        viewModel.Run(Speaker, null, "interactive");
        await WaitIdleAsync(viewModel);
        viewModel.GetStatus(0).Running.Should().BeTrue();

        viewModel.StopRun();
        await WaitIdleAsync(viewModel);
        viewModel.GetStatus(0).Running.Should().BeFalse();
        viewModel.GetStatus(0).State.Should().Be("Active");
    }

    [Fact]
    public async Task SetParameter_IsShownInStatus_AndSaved()
    {
        ChipDemosViewModel viewModel = Create();
        viewModel.Run(Speaker, null, "auto");
        await WaitIdleAsync(viewModel);

        viewModel.SetParameter(Speaker, "frequencyHz", 440);

        viewModel.GetStatus(0).Values.Single(value => value.Key == "frequencyHz").Value.Should().Be(440);
        _settings.Current.ChipDemoParameters[Speaker]["frequencyHz"].Should().Be(440);
    }

    [Fact]
    public void SetParameter_OutOfRange_IsRefused()
    {
        ChipDemosViewModel viewModel = Create();

        Action act = () => viewModel.SetParameter(Speaker, "frequencyHz", 1_000_000);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void UnknownDemo_Scenario_Key_OrMode_IsRefused()
    {
        ChipDemosViewModel viewModel = Create();

        Action unknownDemo = () => viewModel.Run("no-such-demo", null, "auto");
        Action unknownScenario = () => viewModel.Run(PitModes, "no-such-scenario", "auto");
        Action unknownKey = () => viewModel.SetParameter(Speaker, "no-such-key", 1);
        Action unknownMode = () => viewModel.Run(PitModes, null, "forever");

        unknownDemo.Should().Throw<KeyNotFoundException>();
        unknownScenario.Should().Throw<KeyNotFoundException>();
        unknownKey.Should().Throw<KeyNotFoundException>();
        unknownMode.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SavedSelectionAndParameters_AreRestored()
    {
        _settings.Current = UserSettings.Default with
        {
            ChipDemoSelected = Speaker,
            ChipDemoParameters = new Dictionary<string, Dictionary<string, double>>
            {
                [Speaker] = new(StringComparer.Ordinal) { ["frequencyHz"] = 440 },
            },
        };

        ChipDemosViewModel viewModel = Create();

        viewModel.GetStatus(0).SelectedId.Should().Be(Speaker);
        viewModel.GetStatus(0).Values.Single(value => value.Key == "frequencyHz").Value.Should().Be(440);
    }

    [Fact]
    public void SavedScenario_IsRestored()
    {
        ChipDemosViewModel probe = Create();
        IReadOnlyList<ChipDemoScenarioInfo> scenarios = probe.Catalog.Single(demo => demo.Id == PitModes).Scenarios;
        string scenarioId = scenarios[scenarios.Count - 1].Id;
        _settings.Current = UserSettings.Default with
        {
            ChipDemoSelected = PitModes,
            ChipDemoScenarios = new Dictionary<string, string>(StringComparer.Ordinal) { [PitModes] = scenarioId },
        };

        ChipDemosViewModel viewModel = Create();

        viewModel.GetStatus(0).ScenarioId.Should().Be(scenarioId);
    }

    [Fact]
    public void Settings_CompareTheChipDemoFields()
    {
        UserSettings a = UserSettings.Default with { ChipDemoSelected = Speaker };
        UserSettings b = UserSettings.Default with { ChipDemoSelected = PitModes };

        a.Equals(b).Should().BeFalse();
        a.Equals(UserSettings.Default with { ChipDemoSelected = Speaker }).Should().BeTrue();
    }

    [Fact]
    public async Task RunOfAnotherDemo_ShowsItsScenarios_NotThePreviousDemos()
    {
        const string Ppi = "ppi8255.ports";
        ChipDemosViewModel viewModel = Create();
        viewModel.Selected = viewModel.DemoItems.Single(item => item.Id == PitModes);
        IReadOnlyList<ChipScenario> ppiScenarios = viewModel.DemoItems.Single(item => item.Id == Ppi).Demo.Scenarios;
        ChipScenario ppiMode0 = ppiScenarios.Single(scenario => scenario.Id == "mode0");

        // The list must already hold the new demo's scenarios when SelectedScenario changes (what the ComboBox sees).
        bool selectedAlwaysInList = true;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChipDemosViewModel.SelectedScenario) && viewModel.SelectedScenario is { } selected)
            {
                selectedAlwaysInList &= viewModel.Scenarios.Any(scenario => scenario.Title == selected.Title);
            }
        };

        viewModel.Run(Ppi, "mode0", "auto");

        viewModel.Selected!.Id.Should().Be(Ppi);
        viewModel.Scenarios.Select(scenario => scenario.Title).Should().BeEquivalentTo(ppiScenarios.Select(scenario => scenario.Title));
        viewModel.SelectedScenario!.Id.Should().Be("mode0");
        viewModel.SelectedScenario.Description.Should().Be(ppiMode0.Description);
        selectedAlwaysInList.Should().BeTrue();
        viewModel.GetStatus(0).ScenarioId.Should().Be("mode0");
        viewModel.GetStatus(0).SelectedId.Should().Be(Ppi);
        await WaitIdleAsync(viewModel);
    }

    [Fact]
    public void Catalog_ListsThePictureDemosWithoutUiChanges()
    {
        // Podglądy obrazka (etap 3e) pojawiają się z ChipDemoCatalog.CreateAll() bez zmian w widoku; MCGA nie ma jeszcze układu w WpfApp4.
        ChipDemosViewModel viewModel = Create();
        string[] pictureIds = ["picture.tms9918", "picture.cga", "picture.ega", "picture.vga", "picture.vicii", "picture.ted", "picture.cpc"];

        viewModel.Catalog.Select(demo => demo.Id).Should().Contain(pictureIds);
        viewModel.Catalog.Single(demo => demo.Id == "picture.cga").Family.Should().Be("Graphics");
        viewModel.Catalog.Count.Should().Be(ChipDemoCatalog.CreateAll().Count);
    }

    [Fact]
    public void Frame_OfAPictureDemo_IsShownAndSentToMcp()
    {
        // Ramka CGA 320×200 jest rysowana na ramce 640×200 (piksel × 2): MCP podaje ją z rozdzielczością trybu i proporcją piksela.
        ChipDemosViewModel viewModel = Create();

        viewModel.Selected = viewModel.DemoItems.Single(item => item.Id == "picture.cga");

        viewModel.FrameImage.Should().NotBeNull("obraz podglądu jest pokazany na stronie");
        ChipDemoFrameInfo? frame = viewModel.GetFrame("picture.cga");
        frame.Should().NotBeNull();
        (frame!.Width, frame.Height).Should().Be((640, 200));
        (frame.ResolutionWidth, frame.ResolutionHeight).Should().Be((320, 200));
        frame.Argb.Length.Should().Be(640 * 200);
        frame.PixelAspect.Should().BeApproximately((4.0 / 3.0) / (320.0 / 200.0) * 0.5, 0.001);
    }

    [Fact]
    public void Frame_OfADemoWithoutFrame_IsNull()
    {
        ChipDemosViewModel viewModel = Create();

        viewModel.GetFrame("cpu.6809.alu").Should().BeNull();
        viewModel.FrameImage.Should().BeNull();
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("interactive")]
    public async Task Run_6809Scenario_GivesAVerdict(string mode)
    {
        // Regresja: strona czytała migawkę 6809 przed pierwszym resetem i padała (NullReferenceException), więc werdykt nie przychodził.
        const string Cpu6809 = "cpu.6809.alu";
        ChipDemosViewModel viewModel = Create();

        viewModel.Run(Cpu6809, null, mode);
        await WaitIdleAsync(viewModel);

        ChipDemoVerdictInfo? verdict = viewModel.GetResult(Cpu6809);
        verdict.Should().NotBeNull();
        verdict!.Status.Should().Be("Passed");
        verdict.ScenarioId.Should().Be("alu16");
        viewModel.Error.Should().BeNull();
        viewModel.GetStatus(0).Running.Should().Be(mode == "interactive");
    }
}
