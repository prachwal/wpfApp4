using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Ted7360DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("palette"), InlineData("text"), InlineData("ecm"), InlineData("bitmap"), InlineData("raster"), InlineData("timers"), InlineData("voices"), InlineData("noise")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new Ted7360Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void BorderChoice_ShouldColourTheFrameAndTheRegister()
    {
        var demo = new Ted7360Demo();
        demo.SelectScenario("text");
        demo.Reset();

        demo.SetParameter("border", 0x71);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Pixels[0].Should().Be(0xFFFFFFFFu);
        snapshot.Registers.Should().Contain(static r => r.Name == "$FF19" && r.Value == 0xF1);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ModeChoice_ShouldChangeTheFrame()
    {
        var demo = new Ted7360Demo();
        demo.SelectScenario("text");
        demo.Reset();
        var palette = demo.Snapshot().Frame!.Pixels;

        demo.SetParameter("mode", 4);

        demo.Snapshot().Frame!.Pixels.Should().NotEqual(palette);
        demo.Snapshot().Frame!.Resolution.Should().Be((320, 200));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Timers_ShouldRaiseTheirFlagsAndStepShouldProduceAudio()
    {
        var demo = new Ted7360Demo();
        demo.SelectScenario("timers");
        demo.Reset();
        demo.SetParameter("t1", 100);
        demo.SetParameter("load", 1);

        demo.Step(150);

        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "$FF09" && (r.Value & 0x08) != 0);

        demo.Step(200_000);
        demo.Snapshot().Traces.Should().NotBeEmpty();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Standard_ShouldSwitchTheClock()
    {
        var demo = new Ted7360Demo();
        demo.SelectScenario("raster");
        demo.Reset();
        demo.ClockHz.Should().Be(886_724);

        demo.SetParameter("standard", 1);

        demo.ClockHz.Should().Be(894_886);
    }
}
