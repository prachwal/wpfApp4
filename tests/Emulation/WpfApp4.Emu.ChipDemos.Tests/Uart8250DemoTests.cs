using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Uart8250DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPass()
    {
        var demo = new Uart8250Demo();
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(22);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SendAction_ShouldEchoParameterByteThroughLoopback()
    {
        var demo = new Uart8250Demo();
        demo.Reset();
        demo.SetParameter("byte", 0xA5);
        demo.SetParameter("send", 1);

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().Contain(static e => e.Source == "RX" && e.Text == "RBR = A5");
        snapshot.Events.Should().NotContain(static e => e.Source == "TX");
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("init", 0x18)]
    [InlineData("loop", 0x18)]
    [InlineData("modem", 0x18)]
    [InlineData("iir", 0x08)]
    [InlineData("out2", 0x18)]
    public void EveryScenario_ShouldWriteItsMcrIntoLiveUart(string scenarioId, byte mcr)
    {
        var demo = new Uart8250Demo();
        demo.SelectScenario(scenarioId);
        demo.Reset();

        demo.Snapshot().Registers.Single(static r => r.Name == "MCR").Value.Should().Be(mcr);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void LoopScenario_ShouldEchoSendAndRaiseRdaIrq()
    {
        var demo = new Uart8250Demo();
        demo.SelectScenario("loop");
        demo.Reset();

        demo.SetParameter("send", 1);

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().Contain(static e => e.Source == "RX" && e.Text == "RBR = 55");
        snapshot.Events.Should().Contain(static e => e.Source == "IRQ");
    }
}
