using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Pit8253ModesDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void PitDemo_ShouldPassAllDatasheetChecks()
    {
        var verdict = new Pit8253ModesDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(35);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("mode0", 0)]
    [InlineData("mode1", 1)]
    [InlineData("mode2", 2)]
    [InlineData("mode3", 3)]
    [InlineData("mode4", 4)]
    [InlineData("mode5", 5)]
    public void ModeScenario_ShouldProgramItsModeIntoLiveChip(string scenarioId, int mode)
    {
        var demo = new Pit8253ModesDemo();
        demo.SelectScenario(scenarioId);
        demo.Reset();

        demo.Values["mode"].Should().Be(mode);
        demo.Snapshot().Registers.Single(static register => register.Name == "MODE").Value.Should().Be((byte)mode);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Mode2Scenario_ShouldPulseOutLowForOneTickEvery100Ticks()
    {
        var demo = new Pit8253ModesDemo();
        demo.SelectScenario("mode2");
        demo.Reset();

        var lowTicks = new List<int>();
        for (var tick = 1; tick <= 250; tick++)
        {
            demo.Step(4);
            if (!demo.Snapshot().Leds.Single(static led => led.Name == "OUT2").Lit) lowTicks.Add(tick);
        }

        lowTicks.Should().Equal(100, 200);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Mode3Scenario_ShouldSplitPeriodIntoHalves()
    {
        var demo = new Pit8253ModesDemo();
        demo.SelectScenario("mode3");
        demo.Reset();

        var lowTicks = new List<int>();
        for (var tick = 1; tick <= 200; tick++)
        {
            demo.Step(4);
            if (!demo.Snapshot().Leds.Single(static led => led.Name == "OUT2").Lit) lowTicks.Add(tick);
        }

        lowTicks.Should().Equal(Enumerable.Range(50, 50).Concat(Enumerable.Range(150, 50)));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void LatchScenario_ShouldLatchCountAfterSixteenTicks()
    {
        var demo = new Pit8253ModesDemo();
        demo.SelectScenario("latch");
        demo.Reset();

        demo.Step(4 * 16);
        demo.SetParameter("latch", 1);

        demo.Snapshot().Events.Should().Contain(static e => e.Source == "LATCH" && e.Text.Contains("1224", StringComparison.Ordinal));
    }
}
