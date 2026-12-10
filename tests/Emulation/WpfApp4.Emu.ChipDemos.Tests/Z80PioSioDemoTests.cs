using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Z80PioSioDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("pio-modes"), InlineData("pio-bit"), InlineData("sio-async"), InlineData("sio-int")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new Z80PioSioDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Actions_ShouldProgramThePortAndRaiseAnInterruptOnTheSelectedLine()
    {
        var demo = new Z80PioSioDemo();
        demo.SelectScenario("pio-bit");
        demo.Reset();

        demo.SetParameter("program", 1);
        demo.SetParameter("pioin", 1); // 0xA5 ma ustawiony bit 0 (maska przerwań 0xFE)
        demo.SetParameter("ack", 1);

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().Contain(static e => e.Text.Contains("INTA: wektor 20"));
        snapshot.Registers.Should().Contain(static r => r.Name == "PIO A tryb" && r.Value == 3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SioActions_ShouldReceiveAndTransmit()
    {
        var demo = new Z80PioSioDemo();
        demo.SelectScenario("sio-async");
        demo.Reset();

        demo.SetParameter("sioreceive", 1);
        demo.SetParameter("siowrite", 1);

        var snapshot = demo.Snapshot();
        snapshot.Events.Should().Contain(static e => e.Text.Contains("odebrał A5"));
        snapshot.Events.Should().Contain(static e => e.Text.Contains("nadał A5"));
    }
}
