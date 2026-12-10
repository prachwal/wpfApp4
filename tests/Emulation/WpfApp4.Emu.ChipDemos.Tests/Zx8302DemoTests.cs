using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Zx8302DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("rtc"), InlineData("interrupts"), InlineData("microdrive"), InlineData("serial"), InlineData("ipc")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new Zx8302Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldRaiseTheFrameInterruptAndRecordTheLineChange()
    {
        var demo = new Zx8302Demo();
        demo.SelectScenario("interrupts");
        demo.Reset();

        demo.Step(150_000);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Should().Contain(static r => r.Name == "IPL" && r.Value == 2);
        snapshot.Events.Should().Contain(static e => e.Text.Contains("poziom 2"));
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SignalAndClearActions_ShouldRespectTheMask()
    {
        var demo = new Zx8302Demo();
        demo.SelectScenario("interrupts");
        demo.Reset();

        demo.SetParameter("source", 1);
        demo.SetParameter("signal", 1);
        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "IPL" && r.Value == 0);

        demo.SetParameter("mask", 2);
        demo.SetParameter("setmask", 1);
        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "IPL" && r.Value == 2);

        demo.SetParameter("clearsrc", 1);
        demo.Snapshot().Registers.Should().Contain(static r => r.Name == "IPL" && r.Value == 0);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void MicrodriveActions_ShouldStreamBytesThroughTheStatusRegister()
    {
        var demo = new Zx8302Demo();
        demo.SelectScenario("microdrive");
        demo.Reset();

        demo.SetParameter("insert", 1);
        demo.SetParameter("select", 1);
        demo.SetParameter("motor", 1);
        demo.Step(300);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Should().Contain(static r => r.Name == "STATUS" && (r.Value & 0x04) != 0);
        snapshot.Registers.Should().Contain(static r => r.Name == "PC_TCTRL" && r.Text!.Contains("silnik włączony"));
    }
}
