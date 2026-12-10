using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Pia6820DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void LinkDemo_ShouldTransferTextExactlyAndRaiseOneIrqPerByte()
    {
        var demo = new Pia6820LinkDemo();
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(6);
        demo.Reset();
        demo.Step(10_000);
        demo.Snapshot().Text.Should().Be("HELLO PIA");
        demo.Snapshot().Events.Should().Contain(eventItem => eventItem.Text == "ack");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void LinkScenario_PolishShouldTransferTextOnLiveChip()
    {
        var demo = new Pia6820LinkDemo();
        demo.SelectScenario("polish");
        demo.Reset();
        demo.Step(40_000);

        demo.Snapshot().Text.Should().Be("ZAZOLC GESLA JAZN");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ControlLinesDemo_ShouldPass()
    {
        var verdict = new Pia6820ControlLinesDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(11);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ControlLinesDemo_ShouldPulseCa1AndReadPorts()
    {
        var demo = new Pia6820ControlLinesDemo();
        demo.Reset();
        demo.SetParameter("pulseCa1", 1);
        demo.SetParameter("writePrb", 1);

        demo.Snapshot().Events.Should().Contain(eventItem => eventItem.Source == "CA1");
        demo.Snapshot().Events.Should().Contain(eventItem => eventItem.Source == "PRB");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Ca2HandshakeScenario_ShouldReleaseCa2OnReadAndRestoreOnCa1()
    {
        var demo = new Pia6820ControlLinesDemo();
        demo.SelectScenario("ca2hs");
        demo.Reset();
        demo.SetParameter("readPra", 1);
        demo.Snapshot().Leds.Single(static led => led.Name == "CA2").Lit.Should().BeFalse();
        demo.SetParameter("pulseCa1", 1);
        demo.Snapshot().Leds.Single(static led => led.Name == "CA2").Lit.Should().BeTrue();
    }
}
