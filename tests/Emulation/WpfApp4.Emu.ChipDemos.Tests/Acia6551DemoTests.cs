using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Acia6551DemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("loopback")]
    [InlineData("interrupts")]
    [InlineData("errors")]
    [InlineData("config")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new Acia6551Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void LoopbackSend_ShouldSetRdrfAfterTwoFrames()
    {
        var demo = new Acia6551Demo();
        demo.Reset();
        demo.SetParameter("data", 0x37);
        demo.SetParameter("send", 1);
        demo.Step(2_200);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(static register => register.Name == "STATUS").Text.Should().Contain("RDRF");
        snapshot.Registers.Single(static register => register.Name == "DATA").Value.Should().Be(0x37);
        snapshot.Events.Select(static e => e.Source).Should().Contain(["DATA", "TxD", "STATUS"]);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ChangingBaudParameter_ShouldReprogramControlRegister()
    {
        var demo = new Acia6551Demo();
        demo.Reset();
        demo.SetParameter("baud", 15);
        demo.SetParameter("bits", 1);

        demo.Snapshot().Registers.Single(static register => register.Name == "CONTROL").Value.Should().Be(0x3F);
    }
}
