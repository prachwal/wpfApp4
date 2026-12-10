using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Fdc765DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPass()
    {
        var demo = new Fdc765Demo();
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        verdict.Checks.Should().HaveCount(29, "18 dotychczasowych sprawdzeń + 6 (DMA 8237, TC, IRQ6 przez PIC) + 5 (Format Track)");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SenseInterruptAfterSeek_ShouldReportTargetCylinder()
    {
        var demo = new Fdc765Demo();
        demo.Reset();
        demo.SetParameter("cylinder", 17);
        demo.SetParameter("seek", 1);
        demo.Snapshot().Text.Should().Be("ostatni wynik: 2011");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ReadScenario_ShouldTransfer512BytesThroughDmaChannel2AndRaiseIrq6()
    {
        var verdict = new Fdc765Demo().RunScenario("read", CancellationToken.None);
        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));

        var demo = new Fdc765Demo();
        demo.SelectScenario("read");
        demo.SetParameter("cylinder", 3);
        demo.SetParameter("sector", 5);
        demo.SetParameter("read", 1);

        var snapshot = demo.Snapshot(64);
        snapshot.Text.Should().StartWith("ostatni wynik: 000000", "Read Data bez błędów");
        snapshot.Registers.Single(static register => register.Name == "DMA2 adres").Text.Should().Be("1200", "kanał 2 przeszedł 512 B od 1000h");
        snapshot.Registers.Single(static register => register.Name == "DMA2 licznik").Text.Should().Be("FFFF", "licznik 511 doszedł do TC");
        snapshot.Events.Select(static eventItem => eventItem.Text).Should().ContainInOrder("DMA kanał 2: TC", "IRQ6 → PIC", "INTA → wektor 0E, EOI");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void WriteScenario_ShouldReadSourceFromRam()
    {
        var verdict = new Fdc765Demo().RunScenario("write", CancellationToken.None);
        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        verdict.Checks.Should().Contain(static check => check.Name.Contains("RAM 2000h") && check.Passed);

        var demo = new Fdc765Demo();
        demo.SelectScenario("write");
        demo.SetParameter("cylinder", 4);
        demo.SetParameter("sector", 2);
        demo.SetParameter("write", 1);

        var snapshot = demo.Snapshot(64);
        snapshot.Text.Should().StartWith("ostatni wynik: 000000", "Write Data na dyskietkę bez zabezpieczenia");
        snapshot.Registers.Single(static register => register.Name == "DMA2 adres").Text.Should().Be("2200", "kanał 2 odczytał 512 B z RAM od 2000h");
        snapshot.Events.Select(static eventItem => eventItem.Text).Should().ContainInOrder("DMA kanał 2: TC", "IRQ6 → PIC");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ErrorsScenario_ShouldReadWithoutDiskAsNotReady()
    {
        var demo = new Fdc765Demo();
        demo.SelectScenario("errors");
        demo.SetParameter("read", 1);

        demo.Snapshot().Text.Should().StartWith("ostatni wynik: 48", "napęd bez dyskietki: ST0 = IC 01 + NR");
    }
}
