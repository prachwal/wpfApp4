using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class PicCascadeDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void CascadeDemo_ShouldPassAutoMode()
    {
        var verdict = new PicCascadeDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(8);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("irq14")]
    [InlineData("irq8")]
    [InlineData("slaveMask")]
    [InlineData("masterMask")]
    [InlineData("priority")]
    public void CascadeScenario_ShouldPassOnRealCpu(string scenarioId)
    {
        var verdict = new PicCascadeDemo().RunScenario(scenarioId, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, verdict.Error + string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Irq14Scenario_ShouldRunSlaveIsrWithEoiToBothControllers()
    {
        var demo = new PicCascadeDemo();
        demo.SelectScenario("irq14");
        demo.SetParameter("request", 1);
        demo.Step(2000);

        var snapshot = demo.Snapshot(512);
        snapshot.Events.Should().Contain(eventItem => eventItem.Text.Contains("wektor 76", StringComparison.Ordinal));
        snapshot.Events.Should().Contain(eventItem => eventItem.Text == "EOI 20h → slave").And.Contain(eventItem => eventItem.Text == "EOI 20h → master");
        snapshot.Registers.Single(static register => register.Name == "SLAVE").Value.Should().Be(1, "procedurę IRQ14 wykonał 8088");
        snapshot.Registers.Single(static register => register.Name == "S-ISR").Value.Should().Be(0, "EOI do slave kasuje ISR");
        snapshot.Registers.Single(static register => register.Name == "M-ISR").Value.Should().Be(0, "EOI do mastera kasuje ISR");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SlaveMaskScenario_ShouldHoldIrq14UntilMaskCleared()
    {
        var demo = new PicCascadeDemo();
        demo.SelectScenario("slaveMask");
        demo.SetParameter("request", 1);
        demo.Step(2000);

        var blocked = demo.Snapshot().Registers;
        blocked.Single(static register => register.Name == "S-IRR").Value.Should().Be(0x40, "IRQ14 czeka w IRR slave");
        blocked.Single(static register => register.Name == "SLAVE").Value.Should().Be(0);

        demo.SetParameter("slaveMask", 0);
        demo.Step(2000);

        demo.Snapshot().Registers.Single(static register => register.Name == "SLAVE").Value.Should().Be(1);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void MasterMaskScenario_ShouldHoldWholeCascadeUntilIrq2Unmasked()
    {
        var demo = new PicCascadeDemo();
        demo.SelectScenario("masterMask");
        demo.SetParameter("request", 1);
        demo.Step(2000);

        var blocked = demo.Snapshot().Registers;
        blocked.Single(static register => register.Name == "M-IMR").Value.Should().Be(0x04);
        blocked.Single(static register => register.Name == "S-IRR").Value.Should().Be(0x40, "slave trzyma IRQ14");
        blocked.Single(static register => register.Name == "SLAVE").Value.Should().Be(0);

        demo.SetParameter("masterMask", 0);
        demo.Step(2000);

        demo.Snapshot().Registers.Single(static register => register.Name == "SLAVE").Value.Should().Be(1);
    }
}
