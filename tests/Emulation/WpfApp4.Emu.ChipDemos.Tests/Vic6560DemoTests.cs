using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Vic6560DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("text"), InlineData("tall"), InlineData("multi"), InlineData("voices"), InlineData("noise"), InlineData("raster")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new Vic6560Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void TallToggle_ShouldChangeTheFrameAndRegister()
    {
        var demo = new Vic6560Demo();
        demo.SelectScenario("tall");
        demo.Reset();
        demo.Snapshot().Frame!.Resolution.Should().Be((176, 184));

        demo.SetParameter("tall", 1);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Resolution.Should().Be((176, 176));
        snapshot.Registers.Should().Contain(static r => r.Name == "$9003" && (r.Value & 1) == 1 && (r.Value >> 1 & 0x3F) == 11);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void BorderChoice_ShouldColourTheFrameEdgeAndTheRegister()
    {
        var demo = new Vic6560Demo();
        demo.SelectScenario("text");
        demo.Reset();

        demo.SetParameter("border", 5);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Pixels[0].Should().Be(0xFF55A049u);
        snapshot.Registers.Should().Contain(static r => r.Name == "$900F" && (r.Value & 7) == 5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldProduceAudioAndNtscShouldChangeTheClock()
    {
        var demo = new Vic6560Demo();
        demo.SelectScenario("voices");
        demo.Reset();
        demo.ClockHz.Should().Be(1_108_404);
        demo.Step(110_000);
        demo.Snapshot().Traces.Should().NotBeEmpty();

        demo.SetParameter("standard", 1);

        demo.ClockHz.Should().Be(1_022_727);
        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "$9004");
    }
}
