using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

[Trait("Category", "ChipDemos")]
public sealed class AtariPokeyTimersDemoTests
{
    [Theory]
    [InlineData("timers")]
    [InlineData("link16")]
    [InlineData("highpass")]
    [InlineData("random")]
    [InlineData("irq")]
    public void ScenarioPasses(string scenario)
    {
        var verdict = new AtariPokeyTimersDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: oczekiwano {check.Expected}, jest {check.Actual}")));
    }

    [Theory]
    [InlineData(0, 9, 280)]
    [InlineData(1, 9, 1140)]
    [InlineData(2, 9, 13)]
    public void InteractiveDemoRecordsIrqPeriodForSelectedClock(int baseMode, int audf, int period)
    {
        var demo = new AtariPokeyTimersDemo();
        demo.Reset();
        demo.SetParameter("base", baseMode);
        demo.SetParameter("audf", audf);

        demo.Step(period * 3 + 100);

        demo.Snapshot().Events.Should().Contain(e => e.Source == "IRQ" && e.Text == $"okres {period} cykli");
    }
}
