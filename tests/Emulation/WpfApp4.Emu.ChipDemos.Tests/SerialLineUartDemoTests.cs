using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class SerialLineUartDemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("frame-timing")]
    [InlineData("back-to-back")]
    [InlineData("parity")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new SerialLineUartDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SendA_ShouldBeReceivedByBAndShownInText()
    {
        var demo = new SerialLineUartDemo();
        demo.Reset();
        demo.SetParameter("data", 0x2B);
        demo.SetParameter("sendA", 1);
        demo.Step(1_500);

        var snapshot = demo.Snapshot();
        snapshot.Text.Should().Be("B odebrał 2B");
        snapshot.Registers.Single(static register => register.Name == "A nadaje").Value.Should().Be(0);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ParityMismatchParameters_ShouldReportParityError()
    {
        var demo = new SerialLineUartDemo();
        demo.Reset();
        demo.SetParameter("parityA", 1);
        demo.SetParameter("parityB", 2);
        demo.SetParameter("data", 0x43);
        demo.SetParameter("sendA", 1);
        demo.Step(1_500);

        demo.Snapshot().Text.Should().Be("B odebrał 43 PE");
    }
}
