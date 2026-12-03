using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Kbc8042DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void KbcDemo_ShouldPassAutoMode()
    {
        var verdict = new Kbc8042Demo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(6);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("bat")]
    [InlineData("set2")]
    [InlineData("int9")]
    [InlineData("led")]
    [InlineData("e0")]
    public void KbcScenario_ShouldPassOnRealCpu(string scenarioId)
    {
        var verdict = new Kbc8042Demo().RunScenario(scenarioId, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, verdict.Error + string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Int9Scenario_ShouldStoreSet1CodesReadByIsrFrom60h()
    {
        var demo = new Kbc8042Demo();
        demo.SelectScenario("int9");
        demo.SetParameter("send", 1);
        demo.Step(100_000); // odstęp między bajtami 8042 to 10 000 taktów

        var snapshot = demo.Snapshot(512);
        snapshot.Registers.Single(static register => register.Name == "INT9").Value.Should().Be(2, "procedurę INT 9 wykonał 8088 dwa razy (make i break)");
        snapshot.Events.Select(static eventItem => eventItem.Text).Should().ContainInOrder("INTA → wektor 09 (INT 9)", "IRET", "INTA → wektor 09 (INT 9)", "IRET");
    }
}
