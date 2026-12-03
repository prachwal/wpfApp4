using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Pic8259DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void PicDemo_ShouldPassPriorityMaskAndEoiChecks()
    {
        var verdict = new Pic8259IrqChainDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(8);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PicDemo_ShouldAcknowledgeKeyboardAsVector09()
    {
        var demo = new Pic8259IrqChainDemo();
        demo.Reset();
        demo.SetParameter("irq1", 1);
        demo.Step(2000); // INTA wykonuje rig dopiero przy kroku CPU

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().Contain(eventItem => eventItem.Text.Contains("wektor 09", StringComparison.Ordinal));
        snapshot.Events.Should().Contain(static eventItem => eventItem.Source == "EOI").And.Contain(static eventItem => eventItem.Source == "IRET");
        snapshot.Registers.Single(static register => register.Name == "INT9").Value.Should().Be(1, "procedurę INT 9 wykonał 8088");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void NestedScenario_ShouldShowIsr0AndIsr1Together()
    {
        var demo = new Pic8259IrqChainDemo();
        demo.SelectScenario("nested");
        demo.SetParameter("irq1", 1);

        var isrSeen = new HashSet<byte>();
        for (var i = 0; i < 200; i++)
        {
            demo.Step(1000);
            isrSeen.Add(demo.Snapshot().Registers.Single(static register => register.Name == "ISR").Value);
        }

        // Zagnieżdżona procedura IRQ0 trwa ~100 taktów, więc migawki co 1000 taktów widzą głównie ISR=02; EOI zapisuje ISR po zapisie.
        var events = demo.Snapshot(512).Events.Select(static eventItem => eventItem.Text).ToList();
        isrSeen.Should().Contain(0x02, "procedura IRQ1 długo pracuje");
        var inta9 = events.IndexOf("INTA → wektor 09");
        inta9.Should().BeGreaterThanOrEqualTo(0);
        events.Skip(inta9).Should().ContainInOrder("INTA → wektor 08", "EOI 20h → ISR 02", "EOI 20h → ISR 00");
        demo.Snapshot().Registers.Single(static register => register.Name == "INT9").Value.Should().Be(1);
        demo.RunScenario("nested", CancellationToken.None).Status.Should().Be(VerdictStatus.Passed);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SlowHandler_ShouldLoseTicks()
    {
        var verdict = new Pic8259IrqChainDemo().RunScenario("slow", CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().Contain(static check => check.Name == "Długa procedura gubi tiki PIT");
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("timer")]
    [InlineData("pending")]
    [InlineData("nested")]
    [InlineData("mask")]
    [InlineData("aeoi")]
    [InlineData("seoi")]
    [InlineData("slow")]
    [InlineData("ocw3")]
    public void PicScenario_ShouldPassOnRealCpu(string scenarioId)
    {
        var verdict = new Pic8259IrqChainDemo().RunScenario(scenarioId, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, verdict.Error + string.Join("; ", verdict.Checks.Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Ocw3Scenario_ShouldShowRegistersReadByCpuDespiteSnapshots()
    {
        var demo = new Pic8259IrqChainDemo();
        demo.SelectScenario("ocw3");

        for (var i = 0; i < 60; i++)
        {
            demo.Step(1000);
            demo.Snapshot(); // migawka nie może przełączać OCW3 widzianego przez CPU
        }

        var registers = demo.Snapshot().Registers;
        registers.Single(static register => register.Name == "INT8").Value.Should().BeGreaterThan(0);
        registers.Single(static register => register.Name == "IRR (CPU)").Value.Should().Be(0x02);
        registers.Single(static register => register.Name == "ISR (CPU)").Value.Should().Be(0x01);
    }

}
