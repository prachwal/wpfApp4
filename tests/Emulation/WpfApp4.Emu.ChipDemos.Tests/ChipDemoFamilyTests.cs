using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ChipDemoFamilyTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Family_ShouldFollowCapabilities()
    {
        // Sprawdzamy regułę (Frame → Graficzne, Audio → Dźwiękowe, reszta → Scenariuszowe), a nie liczby:
        // katalog rośnie etapami (VIC-II, Atari, AY, podglądy obrazu wchodzą później), więc stałe liczby by się rozjeżdżały.
        var demos = ChipDemoCatalog.CreateAll();

        foreach (var demo in demos)
        {
            var expected = demo.Capabilities.HasFlag(DemoCapabilities.Frame) ? DemoFamily.Graphics
                : demo.Capabilities.HasFlag(DemoCapabilities.Audio) ? DemoFamily.Sound : DemoFamily.Scenario;
            demo.Family.Should().Be(expected, demo.Id);
        }

        var audioIds = demos.Where(static demo => demo.Capabilities.HasFlag(DemoCapabilities.Audio) && !demo.Capabilities.HasFlag(DemoCapabilities.Frame)).Select(static demo => demo.Id).ToArray();
        demos.Where(static demo => demo.Family == DemoFamily.Sound).Select(static demo => demo.Id).Should().BeEquivalentTo(audioIds);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void RegistersCapability_ShouldReturnNonEmptyRegisterList()
    {
        foreach (var demo in ChipDemoCatalog.CreateAll().Where(static d => d.Capabilities.HasFlag(DemoCapabilities.Registers)))
        {
            demo.Reset();
            demo.Snapshot().Registers.Should().NotBeEmpty(demo.Id);
        }
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void FrameCapability_ShouldKeepFourByThreeOnScreen()
    {
        var wrong = new List<string>();
        // picture.*: ramka ma ramkę ekranu i skalę trybu, proporcje obrazu pilnują PicturePreview*Tests.
        // atari.*: proporcja piksela (0,857; 1,04 przy trybie szerokim) jest przypięta w AtariChipDemoTests jako odwzorowanie geometrii zegara kolorów, nie jako rozciąganie do 4:3.
        foreach (var demo in ChipDemoCatalog.CreateAll().Where(static d => d.Capabilities.HasFlag(DemoCapabilities.Frame) && !d.Id.StartsWith("atari.", StringComparison.Ordinal) && !d.Id.StartsWith("picture.", StringComparison.Ordinal)))
        {
            demo.Reset();
            demo.Step(demo.ClockHz / 50);
            var frame = demo.Snapshot().Frame;
            frame.Should().NotBeNull(demo.Id);
            var ratio = frame!.Width * frame.PixelAspect / frame.Height;
            if (Math.Abs(ratio - 4d / 3) > 0.02) wrong.Add($"{demo.Id}: {frame.Width}x{frame.Height} PAR {frame.PixelAspect:F3} -> {ratio:F3}");
        }

        string.Join("; ", wrong).Should().BeEmpty("ramka na ekranie ma mieć proporcje 4:3");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Scenarios_ShouldBeEqualById_SoComboBoxSelectionMatchesFreshLists()
    {
        foreach (var demo in ChipDemoCatalog.CreateAll().Where(static d => d.Scenarios.Count > 0))
        {
            demo.Scenarios.Should().Equal(demo.Scenarios, $"{demo.Id}: lista budowana od nowa musi zawierać równe elementy");
        }
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SidVoicesChord_ShouldBeToggle()
    {
        new SidVoicesDemo().Parameters.Should().ContainSingle(static parameter => parameter.Key == "chord" && parameter.Kind == DemoParameterKind.Toggle);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ActionParameter_ShouldNotBeStoredInValues()
    {
        var demo = new ScenarioDemo();

        demo.SetParameter("fire", 1);

        demo.ActionChanges.Should().Be(1);
        demo.Values["fire"].Should().Be(0);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SelectScenario_ShouldApplyPresetAndReset()
    {
        var demo = new ScenarioDemo();
        demo.ScenarioId.Should().Be("a");

        demo.SelectScenario("b");

        demo.ScenarioId.Should().Be("b");
        demo.Values["mode"].Should().Be(1);
        demo.ResetCount.Should().Be(1);
        var act = () => demo.SelectScenario("x");
        act.Should().Throw<KeyNotFoundException>();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void RunScenario_ShouldReturnVerdictWithScenarioPresetValues()
    {
        var verdict = new ScenarioDemo().RunScenario("a", CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed);
        verdict.ScenarioId.Should().Be("a");
        verdict.Parameters["mode"].Should().Be(2);
        verdict.Checks.Should().ContainSingle();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void AllScenarioDemos_ShouldHaveConsistentScenarios()
    {
        var demos = ChipDemoCatalog.CreateAll().Where(static demo => demo.Scenarios.Count > 0).Append(new ScenarioDemo()).ToArray();

        demos.Should().NotBeEmpty();
        foreach (var demo in demos) AssertScenarioInvariants(demo);
    }

    private static void AssertScenarioInvariants(ChipDemo demo)
    {
        demo.Scenarios.Select(static scenario => scenario.Id).Should().OnlyHaveUniqueItems(demo.Id);
        foreach (var scenario in demo.Scenarios)
        {
            foreach (var (key, value) in scenario.Preset ?? new Dictionary<string, double>())
            {
                var parameter = demo.Parameters.Single(parameter => parameter.Key == key);
                value.Should().BeInRange(parameter.Min, parameter.Max, $"{demo.Id}/{scenario.Id}/{key}");
            }
            foreach (var key in scenario.ParameterKeys ?? Array.Empty<string>()) demo.Parameters.Should().Contain(parameter => parameter.Key == key);
            var verdict = demo.RunScenario(scenario.Id, CancellationToken.None);
            verdict.Status.Should().Be(VerdictStatus.Passed, $"{demo.Id}/{scenario.Id}: {verdict.Error} " +
                string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        }
        var scenarioChecks = demo.Scenarios.Sum(scenario => demo.RunScenario(scenario.Id, CancellationToken.None).Checks.Count);
        var auto = demo.RunAuto(CancellationToken.None);
        auto.Status.Should().Be(VerdictStatus.Passed, demo.Id);
        auto.Checks.Count.Should().Be(scenarioChecks, demo.Id);
    }

    private sealed class ScenarioDemo : ChipDemo
    {
        public int ResetCount { get; private set; }
        public int ActionChanges { get; private set; }
        public override string Id => "test.scenarios";
        public override string Chip => "test";
        public override string Group => "test";
        public override string Title => "test";
        public override string Description => "test";
        public override long ClockHz => 1000;
        public override DemoCapabilities Capabilities => DemoCapabilities.None;
        public override IReadOnlyList<DemoParameter> Parameters =>
        [
            new("mode", "Tryb", DemoParameterKind.Number, 0, 0, 3),
            new("fire", "Strzał", DemoParameterKind.Action, 0, 0, 1),
        ];
        public override IReadOnlyList<ChipScenario> Scenarios =>
        [
            new("a", "A", "opis", new Dictionary<string, double> { ["mode"] = 2 }, ["mode"]),
            new("b", "B", "opis", new Dictionary<string, double> { ["mode"] = 1 }),
        ];
        protected override void OnReset() => ResetCount++;
        protected override void OnStep(long cycles) { }
        protected override void OnParameterChanged(string key, double value) { if (key == "fire") ActionChanges++; }
        protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);
        protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
            => [DemoCheck.Equal($"tryb {scenarioId}", scenarioId == "a" ? 2d : 1d, values["mode"])];
    }
}
