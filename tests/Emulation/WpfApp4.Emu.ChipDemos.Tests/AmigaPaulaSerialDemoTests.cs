using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AmigaPaulaSerialDemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("loopback")]
    [InlineData("nine-bit")]
    [InlineData("overrun")]
    [InlineData("break-lines")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new AmigaPaulaSerialDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SendInLoopback_ShouldFillSerdatrAfterTwoCharacterTimes()
    {
        var demo = new AmigaPaulaSerialDemo();
        demo.Reset();
        demo.SetParameter("period", 9);
        demo.SetParameter("data", 0x4D);
        demo.SetParameter("send", 1);
        demo.Step(400);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(static register => register.Name == "SERDATR dane").Text.Should().Be("04D");
        snapshot.Registers.Single(static register => register.Name == "SERDATR flagi").Text.Should().Contain("RBF=1");
        snapshot.Events.Select(static e => e.Source).Should().Contain(["SERDAT", "TxD", "INTREQ"]);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SelectScenario_ShouldKeepParametersApplied()
    {
        var demo = new AmigaPaulaSerialDemo();
        demo.SelectScenario("nine-bit");
        demo.SetParameter("nine", 1);

        demo.Snapshot().Registers.Single(static register => register.Name == "SERPER").Text.Should().Contain("9 bitów");
    }
}
