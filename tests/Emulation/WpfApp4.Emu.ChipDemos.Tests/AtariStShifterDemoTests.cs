using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AtariStShifterDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("modes"), InlineData("palette"), InlineData("base"), InlineData("interrupts")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new AtariStShifterDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(0, 320, 200), InlineData(1, 640, 200), InlineData(2, 640, 400)]
    public void Mode_ShouldReportNativeResolutionAndPaintThePage(int mode, int width, int height)
    {
        var demo = new AtariStShifterDemo();
        demo.Reset();
        demo.SetParameter("mode", mode);

        var frame = demo.Snapshot().Frame!;

        frame.Resolution.Should().Be((width, height));
        frame.Pixels.Distinct().Count().Should().BeGreaterThan(1);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldRecordVblOncePerFrame()
    {
        var demo = new AtariStShifterDemo();
        demo.Reset();

        demo.Step(8_021_247 / 50 * 3);

        demo.Snapshot().Events.Count(static e => e.Source == "VBL").Should().Be(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SetColor_ShouldChangeTheFrame()
    {
        var demo = new AtariStShifterDemo();
        demo.Reset();
        var before = demo.Snapshot().Frame!.Pixels[0];
        // wpis 0 jest tłem górnych pasów (x < 20): ustaw zielony
        demo.SetParameter("entry", 0); demo.SetParameter("green", 7); demo.SetParameter("red", 0);
        demo.SetParameter("setcolor", 1);

        demo.Snapshot().Frame!.Pixels[0].Should().NotBe(before).And.Be(0xFF00FF00u);
    }
}
