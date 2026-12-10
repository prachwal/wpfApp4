using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Mc6850AciaDemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("reset")]
    [InlineData("loopback")]
    [InlineData("fifo")]
    [InlineData("control")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new Mc6850AciaDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void LoopbackSend_ShouldShowRdrfAndData()
    {
        var demo = new Mc6850AciaDemo();
        demo.Reset();
        demo.SetParameter("data", 0x37);
        demo.SetParameter("send", 1);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Single(static r => r.Name == "STATUS").Text.Should().Contain("RDRF");
        snapshot.Registers.Single(static r => r.Name == "TDR").Value.Should().Be(0x37);
        snapshot.Events.Select(static e => e.Source).Should().Contain("TDR");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void RxIrqParameter_ShouldProgramControlBit7()
    {
        var demo = new Mc6850AciaDemo();
        demo.Reset();
        demo.SetParameter("rxirq", 1);

        demo.Snapshot().Registers.Single(static r => r.Name == "CR").Value.Should().Be(0x95);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void MasterReset_ShouldClearControlAndQueue()
    {
        var demo = new Mc6850AciaDemo();
        demo.Reset();
        demo.SetParameter("far", 1);
        demo.SetParameter("reset", 1);

        var registers = demo.Snapshot().Registers;
        registers.Single(static r => r.Name == "CR").Value.Should().Be(0);
        registers.Single(static r => r.Name == "FIFO").Value.Should().Be(0);
    }
}
