using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class PpiPicDemoTests
{
    [Fact(Skip = "Pic8259IrqChainDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void PicDemo_ShouldPassPriorityMaskAndEoiChecks() { }

    [Fact(Skip = "Pic8259IrqChainDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void PicDemo_ShouldAcknowledgeKeyboardAsVector09() { }

    [Fact(Skip = "Pic8259IrqChainDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void NestedScenario_ShouldShowIsr0AndIsr1Together() { }

    [Fact(Skip = "Pic8259IrqChainDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void SlowHandler_ShouldLoseTicks() { }

    // Przypadki: timer, pending, nested, mask, aeoi, seoi, slow, ocw3.
    [Fact(Skip = "Pic8259IrqChainDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void PicScenario_ShouldPassOnRealCpu() { }

    [Fact(Skip = "Pic8259IrqChainDemo: Zależy od demonstracji etapu 3 (układ nie jest jeszcze w WpfApp4.Emu.ChipDemos); asercje zostają w źródle wpf-app."), Trait("Category", "ChipDemos")]
    public void Ocw3Scenario_ShouldShowRegistersReadByCpuDespiteSnapshots() { }
    [Fact, Trait("Category", "ChipDemos")]
    public void PpiDemo_ShouldPassAllSixteenControlWords()
    {
        var verdict = new Ppi8255PortsDemo().RunAuto(CancellationToken.None);
        // Checki słów sterujących zaczynają się od kodu szesnastkowego (80–9B); reszta to BSR i tryby 1–2.
        var controlWordChecks = verdict.Checks.Where(static check => char.IsAsciiDigit(check.Name[0])).ToArray();

        controlWordChecks.Should().HaveCount(80);
        controlWordChecks.Should().OnlyContain(static check => check.Passed, string.Join("; ", controlWordChecks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PpiDemo_ShouldPassModesOneAndTwoHandshakeChecks()
    {
        var verdict = new Ppi8255PortsDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(84);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PpiDemo_ShouldExposePortCAndBsrState()
    {
        var demo = new Ppi8255PortsDemo();
        demo.Reset();
        demo.SetParameter("control", 0x80);
        demo.SetParameter("bit", 3);
        demo.SetParameter("set", 1);
        demo.SetParameter("bsr", 1);

        demo.Snapshot().Registers.Single(static register => register.Name == "C").Value.Should().Be(0x08);
        demo.Snapshot().Events.Should().Contain(eventItem => eventItem.Source == "BSR" && eventItem.Text.Contains("PC3", StringComparison.Ordinal));
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("mode0", 0x80)]
    [InlineData("xt", 0x99)]
    [InlineData("bsr", 0x80)]
    [InlineData("mode1in", 0xB0)]
    [InlineData("mode1out", 0xA0)]
    [InlineData("mode2", 0xC0)]
    public void ControlScenario_ShouldLoadItsControlWordIntoLivePpi(string scenarioId, byte control)
    {
        var demo = new Ppi8255PortsDemo();
        demo.SelectScenario(scenarioId);
        demo.Reset();

        demo.Snapshot().Registers.Single(static register => register.Name == "CTRL").Value.Should().Be(control);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void XtScenario_ShouldDecodeA_InB_OutC_InAsInXtBios()
    {
        var demo = new Ppi8255PortsDemo();
        demo.SelectScenario("xt");
        demo.Reset();

        demo.Snapshot().Registers.Single(static register => register.Name == "CTRL").Text.Should().Be("A:IN B:OUT C:IN/IN");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void BsrScenario_ShouldSetPortCBitOnLivePpi()
    {
        var demo = new Ppi8255PortsDemo();
        demo.SelectScenario("bsr");
        demo.Reset();
        demo.SetParameter("bit", 3);
        demo.SetParameter("set", 1);
        demo.SetParameter("bsr", 1);

        demo.Snapshot().Registers.Single(static register => register.Name == "C").Value.Should().Be(0x08);
    }
}
