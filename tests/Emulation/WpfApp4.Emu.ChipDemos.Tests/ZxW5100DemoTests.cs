using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ZxW5100DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("registers"), InlineData("sockets"), InlineData("udp"), InlineData("tcp")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new ZxW5100Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void BlockedTarget_ShouldNeverLeaveAndShowTimeout()
    {
        var demo = new ZxW5100Demo();
        demo.SelectScenario("sockets");
        demo.Reset();

        demo.SetParameter("mode", 1);
        demo.SetParameter("open", 1);
        demo.SetParameter("target", 1); // 8.8.8.8
        demo.SetParameter("connect", 1);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Should().Contain(static r => r.Name == "S0_IR" && r.Text == "TIMEOUT");
        snapshot.Registers.Should().Contain(static r => r.Name == "S0_SR" && r.Value == 0);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void EchoTarget_ShouldComeBackThroughTheLoopbackServer()
    {
        var demo = new ZxW5100Demo();
        demo.SelectScenario("udp");
        demo.Reset();

        demo.SetParameter("mode", 2);
        demo.SetParameter("open", 1);
        demo.SetParameter("length", 6);
        demo.SetParameter("send", 1);
        SpinWait.SpinUntil(() =>
        {
            demo.Step(1000);
            return demo.Snapshot().Registers.Any(static r => r.Name == "S0_RX_RSR" && r.Text!.StartsWith("14 ", StringComparison.Ordinal));
        }, 3000).Should().BeTrue("odpowiedź echo ma 8 bajtów nagłówka i 6 danych");

        demo.SetParameter("recv", 1);
        demo.Snapshot().Events.Should().Contain(static e => e.Text.Contains("414243444546"));
    }
}
