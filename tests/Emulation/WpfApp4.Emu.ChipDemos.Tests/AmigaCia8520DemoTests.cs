using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AmigaCia8520DemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("overlay")]
    [InlineData("drive")]
    [InlineData("flag")]
    [InlineData("tod")]
    [InlineData("timers")]
    [InlineData("serial")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new AmigaCia8520Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void OvlParameter_ShouldSwitchOverlayAndReportPins()
    {
        var demo = new AmigaCia8520Demo();
        demo.Reset();
        demo.SetParameter("ovl", 0);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(static r => r.Name == "A.PRA").Text.Should().Contain("wył.");
        snapshot.Events.Select(static e => e.Text).Should().Contain(text => text.Contains("OVL wył."));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void KeyAction_ShouldFillSdrAndRaiseIrq()
    {
        var demo = new AmigaCia8520Demo();
        demo.Reset();
        demo.SetParameter("data", 0x5B);
        demo.SetParameter("key", 1);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(static r => r.Name == "A.SDR").Value.Should().Be(0x5B);
        snapshot.Registers.Single(static r => r.Name == "A.ICR").Text.Should().Contain("SP");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void StartedTimerA_ShouldCountDownWithEClock()
    {
        var demo = new AmigaCia8520Demo();
        demo.Reset();
        demo.SetParameter("latch", 50);
        demo.SetParameter("start", 1);
        demo.Step(60);

        demo.Snapshot().Registers.Single(static r => r.Name == "A.ICR").Text.Should().Contain("TA");
    }
}
