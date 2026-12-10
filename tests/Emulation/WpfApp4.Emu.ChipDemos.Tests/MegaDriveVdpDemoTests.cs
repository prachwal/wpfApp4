using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class MegaDriveVdpDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("ports"), InlineData("cram"), InlineData("planes"), InlineData("scroll"), InlineData("sprites"), InlineData("dma"), InlineData("interrupts")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new MegaDriveVdpDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(3);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(0, 224), InlineData(1, 240)]
    public void Frame_ShouldShowThePlanesAndSpritesForBothRegions(int region, int lines)
    {
        var demo = new MegaDriveVdpDemo();
        demo.Reset();
        demo.SetParameter("region", region);

        var frame = demo.Snapshot().Frame!;

        frame.Resolution.Should().Be((320, lines));
        frame.Pixels.Distinct().Count().Should().BeGreaterThan(8);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldRecordOneVblPerFrame()
    {
        var demo = new MegaDriveVdpDemo();
        demo.Reset();
        demo.SetParameter("animate", 0);

        demo.Step(3420L * 262 * 3);

        demo.Snapshot().Events.Count(static e => e.Source == "VBL").Should().Be(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Animate_ShouldMoveTheSceneBetweenFrames()
    {
        var demo = new MegaDriveVdpDemo();
        demo.Reset();
        demo.SetParameter("animate", 1);
        var before = demo.Snapshot().Frame!.Pixels;

        demo.Step(3420L * 262 * 4);

        demo.Snapshot().Frame!.Pixels.Should().NotEqual(before);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SetColor_ShouldChangeTheFrame()
    {
        var demo = new MegaDriveVdpDemo();
        demo.Reset();
        demo.SetParameter("animate", 0);
        var before = demo.Snapshot().Frame!.Pixels[0];
        // wpis 0 CRAM jest tłem; kafelki planów rysują się nad nim, ale lewy górny róg NTSC (linie 0..7) jest poza obrazem
        demo.SetParameter("entry", 0); demo.SetParameter("red", 0); demo.SetParameter("green", 7); demo.SetParameter("blue", 0);
        demo.SetParameter("setcolor", 1);

        var pixels = demo.Snapshot().Frame!.Pixels;
        pixels.Should().Contain(0xFF00FF00u);
        before.Should().NotBe(0xFF00FF00u);
    }
}
