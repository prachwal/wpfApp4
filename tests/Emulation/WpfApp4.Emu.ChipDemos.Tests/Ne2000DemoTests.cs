using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Ne2000DemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("registers")]
    [InlineData("transmit")]
    [InlineData("receive-filter")]
    [InlineData("ring-overflow")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new Ne2000Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SendAction_ShouldPutPaddedFrameOnBackendAndSetPtx()
    {
        var demo = new Ne2000Demo();
        demo.Reset();
        demo.SetParameter("send", 1);

        var snapshot = demo.Snapshot();
        snapshot.Text.Should().Contain("TX 1 pakietów / 60 B").And.Contain("na kablu 60 B");
        (snapshot.Registers.Single(static register => register.Name == "ISR").Value & 0x02).Should().Be(0x02, "ISR.PTX");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void InjectAndDrain_ShouldMoveFrameThroughRing()
    {
        var demo = new Ne2000Demo();
        demo.Reset();
        demo.SetParameter("inject", 1);
        demo.Snapshot().Registers.Single(static register => register.Name == "CURR").Value.Should().Be(0x48);
        demo.SetParameter("drain", 1);

        var snapshot = demo.Snapshot();
        snapshot.Text.Should().Contain("odebrano 60 B z pierścienia");
        snapshot.Registers.Single(static register => register.Name == "BNRY").Value.Should().Be(0x47);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ForeignUnicast_ShouldBeFilteredUntilPromiscuous()
    {
        var demo = new Ne2000Demo();
        demo.Reset();
        demo.SetParameter("kind", 1);
        demo.SetParameter("inject", 1);
        demo.Snapshot().Registers.Single(static register => register.Name == "CURR").Value.Should().Be(0x47);

        demo.SetParameter("rcr", 3);
        demo.SetParameter("inject", 1);
        demo.Snapshot().Registers.Single(static register => register.Name == "CURR").Value.Should().Be(0x48);
    }
}
