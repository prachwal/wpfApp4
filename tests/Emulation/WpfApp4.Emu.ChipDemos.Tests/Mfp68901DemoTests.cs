using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Mfp68901DemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("timers")]
    [InlineData("gpip")]
    [InlineData("interrupts")]
    [InlineData("vector")]
    [InlineData("usart")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new Mfp68901Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void TimerC_ShouldRaiseChannelFiveInIprb()
    {
        var demo = new Mfp68901Demo();
        demo.Reset();
        demo.SetParameter("start", 1); // Timer C, /64, TCDR = 192
        demo.Step(64 * 192);

        var snapshot = demo.Snapshot();
        (snapshot.Registers.Single(static r => r.Name == "IPRB").Value & 0x20).Should().Be(0x20); // Timer D (USART) also ticks, so bit 4 may be set too
        snapshot.Registers.Single(static r => r.Name == "IRQ").Value.Should().Be(6);
        snapshot.Events.Select(static e => e.Source).Should().Contain("IPR");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SeiAcknowledge_ShouldSetInServiceBitUntilEoi()
    {
        var demo = new Mfp68901Demo();
        demo.Reset();
        demo.SetParameter("sei", 1);
        demo.SetParameter("aer", 0);
        demo.SetParameter("gpip", 0xEF); // GPIP4 falls: channel 6
        demo.SetParameter("ack", 1);

        demo.Snapshot().Registers.Single(static r => r.Name == "ISRB").Value.Should().Be(0x40);
        demo.SetParameter("eoi", 1);
        demo.Snapshot().Registers.Single(static r => r.Name == "ISRB").Value.Should().Be(0);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ReceivedByte_ShouldBeReadFromUdr()
    {
        var demo = new Mfp68901Demo();
        demo.Reset();
        demo.SetParameter("data", 0x5A);
        demo.SetParameter("rx", 1);
        demo.SetParameter("udr", 1);

        demo.Snapshot().Text.Should().Contain("5A");
    }
}
