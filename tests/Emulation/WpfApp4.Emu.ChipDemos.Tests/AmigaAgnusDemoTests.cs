using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AmigaAgnusDemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("copper-raster"), InlineData("blitter-copy"), InlineData("blitter-line"), InlineData("blitter-fill"), InlineData("copper-blitter")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new AmigaAgnusDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Frame_ShouldShowCopperBarsOverTheBackground()
    {
        var demo = new AmigaAgnusDemo();
        demo.Reset();
        demo.SetParameter("animate", 0);
        demo.Step(AmigaProfile.FrameCycles * 2);

        var colors = demo.Snapshot().Frame!.Pixels.Distinct().Count();

        colors.Should().BeGreaterThan(8, "tło i rampy jasności czterech pasów");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Animation_ShouldMoveTheBars()
    {
        var demo = new AmigaAgnusDemo();
        demo.Reset();
        demo.Step(AmigaProfile.FrameCycles * 2);
        var first = (uint[])demo.Snapshot().Frame!.Pixels.Clone();

        demo.Step(AmigaProfile.FrameCycles * 40);

        demo.Snapshot().Frame!.Pixels.Should().NotEqual(first);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("blitter-copy"), InlineData("blitter-line"), InlineData("blitter-fill")]
    public void LiveBlit_ShouldDrawOnTheBitplaneAndReportBusy(string scenario)
    {
        var demo = new AmigaAgnusDemo();
        demo.SelectScenario(scenario);

        demo.SetParameter("blit", 1);
        var busy = demo.Snapshot().Registers.Single(static r => r.Name == "DMACONR").Text;
        demo.Step(AmigaProfile.FrameCycles * 3);
        var snapshot = demo.Snapshot();

        busy.Should().Contain("BBUSY = 1");
        snapshot.Registers.Single(static r => r.Name == "DMACONR").Text.Should().Contain("BBUSY = 0");
        snapshot.Registers.Single(static r => r.Name == "INTREQ").Text.Should().Contain("BLIT zgłoszone");
        snapshot.Frame!.Pixels.Distinct().Count().Should().BeGreaterThan(1);
        snapshot.Events.Should().Contain(static e => e.Source == "BLTSIZE");
    }
}
