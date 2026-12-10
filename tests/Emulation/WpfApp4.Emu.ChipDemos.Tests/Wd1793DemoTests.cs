using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Wd1793DemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}"));

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("seek-restore")]
    [InlineData("read-sector")]
    [InlineData("write-sector")]
    [InlineData("force-interrupt")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new Wd1793Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict) + verdict.Error);
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPassAllScenarios()
    {
        var verdict = new Wd1793Demo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict) + verdict.Error);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ReadAction_ShouldShowTrackAndStatusRegisters()
    {
        var demo = new Wd1793Demo();
        demo.Reset();
        demo.SetParameter("track", 9);
        demo.SetParameter("sector", 4);
        demo.SetParameter("read", 1);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(static register => register.Name == "TRACK").Value.Should().Be(9);
        snapshot.Registers.Single(static register => register.Name == "INTRQ").Value.Should().Be(1);
        snapshot.Text.Should().StartWith("Read Sector: STATUS=");
    }
}
