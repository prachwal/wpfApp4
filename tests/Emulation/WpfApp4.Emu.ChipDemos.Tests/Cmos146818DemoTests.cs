using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Cmos146818DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPass()
    {
        var verdict = new Cmos146818Demo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ConfigScenario_ShouldShowAtDefaultsOnLiveRegisters()
    {
        var demo = new Cmos146818Demo();
        demo.SelectScenario("config");
        demo.Reset();

        var registers = demo.Snapshot().Registers;
        registers.Single(static r => r.Name == "FDD").Value.Should().Be(0x22);
        registers.Single(static r => r.Name == "HDD").Value.Should().Be(0x20);
        registers.Single(static r => r.Name == "RAM+").Text.Should().Be("1024 KiB");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PeriodicScenario_ShouldRaiseIrq8Every32Cycles()
    {
        var demo = new Cmos146818Demo();
        demo.SelectScenario("periodic");
        demo.Reset();

        demo.Step(16);
        demo.Snapshot().Leds.Single(static led => led.Name == "IRQ8").Lit.Should().BeFalse();

        demo.Step(16);
        demo.Snapshot().Leds.Single(static led => led.Name == "IRQ8").Lit.Should().BeTrue();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ClockScenario_ShouldRollSecondOverOnLiveChip()
    {
        var demo = new Cmos146818Demo();
        demo.SelectScenario("clock");
        demo.Reset();
        demo.SetParameter("write", 1);
        var minutesBefore = demo.Snapshot().Registers.Single(static r => r.Name == "MIN").Value;

        demo.Step(32_768);

        // Start zegara nie jest stały (BCD); sprawdzamy przejście sekundy i +1 minuta w BCD.
        var registers = demo.Snapshot().Registers;
        registers.Single(static r => r.Name == "SEC").Value.Should().Be(0x00);
        var expected = minutesBefore == 0x59 ? 0x00 : (minutesBefore & 0x0F) == 9 ? (minutesBefore & 0xF0) + 0x10 : minutesBefore + 1;   // BCD, zależny od godziny uruchomienia
        registers.Single(static r => r.Name == "MIN").Value.Should().Be((byte)expected);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ManualScenario_ShouldWriteSelectedRegister()
    {
        var demo = new Cmos146818Demo();
        demo.SelectScenario("manual");
        demo.Reset();
        demo.SetParameter("value", 0x34);
        demo.SetParameter("write", 1);

        demo.Snapshot().Registers.Single(static r => r.Name == "FDD").Value.Should().Be(0x34);
    }
}
