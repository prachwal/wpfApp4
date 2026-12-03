using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Via6522DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void ShiftDemo_ShouldPassExternalAndInternalModes()
    {
        var verdict = new Via6522ShiftHandshakeDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(20);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ShiftCa2PulseScenario_ShouldReleaseCa2ForOneCycle()
    {
        var demo = new Via6522ShiftHandshakeDemo();
        demo.SelectScenario("ca2pulse");
        demo.Reset();
        demo.SetParameter("readOra", 1);
        demo.Snapshot().Leds.Single(static led => led.Name == "CA2").Lit.Should().BeFalse();
        demo.Step(1);
        demo.Snapshot().Leds.Single(static led => led.Name == "CA2").Lit.Should().BeTrue();
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ShiftDemo_ShouldClockExternalModeMsbFirst(int mode)
    {
        var demo = new Via6522ShiftHandshakeDemo();
        demo.Reset();
        demo.SetParameter("srMode", mode);
        demo.SetParameter("srValue", 0xA5);
        for (var bit = 0; bit < 8; bit++) demo.SetParameter("clock", 1);

        demo.Snapshot().Registers.Single(static register => register.Name == "SR").Value.Should().Be(0xA5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void TimersDemo_ShouldPass()
    {
        var verdict = new Via6522TimersDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(11);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void T2PulseScenario_ShouldRaiseT2FlagAfterLatchPulses()
    {
        var demo = new Via6522TimersDemo();
        demo.SelectScenario("t2pb6");
        demo.Reset();
        for (var pulse = 0; pulse < 3; pulse++) demo.SetParameter("pb6Pulse", 1);

        (demo.Snapshot().Registers.Single(static register => register.Name == "IFR").Value & 0x20).Should().NotBe(0);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(2)]
    [InlineData(100)]
    [InlineData(65535)]
    public void FreeRunDemo_ShouldShowLatchPlusTwoPeriod(int latch)
    {
        var demo = new Via6522TimersDemo();
        demo.Reset();
        demo.SetParameter("t1Mode", 3);
        demo.SetParameter("t1Latch", latch);
        for (var cycle = 0; cycle < 3 * (latch + 2L); cycle++) demo.Step(1);

        var risingEdges = demo.Snapshot().Events.Where(static item => item.Source == "PB7" && item.Text == "↑").Select(static item => item.Cycle).ToArray();
        risingEdges.Should().HaveCountGreaterThanOrEqualTo(2);
        (risingEdges[1] - risingEdges[0]).Should().Be(2 * (latch + 2L));
        demo.Snapshot().Registers.Single(static register => register.Name == "ACR").Value.Should().Be(0xC0);
    }
}
