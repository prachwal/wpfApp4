using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Tms9918DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("modes"), InlineData("sprites"), InlineData("limit"), InlineData("collision"), InlineData("status")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new Tms9918Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(4);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void EveryMode_ShouldDrawAFrameWithMoreThanOneColour(int mode)
    {
        var demo = new Tms9918Demo();
        demo.Reset();
        demo.SetParameter("mode", mode);

        var frame = demo.Snapshot().Frame!;

        frame.Pixels.Distinct().Count().Should().BeGreaterThanOrEqualTo(mode == 3 ? 2 : 3, "tryb Text ma dwa kolory, pozostałe więcej");
        (frame.Width * frame.PixelAspect / frame.Height).Should().BeApproximately(4.0 / 3.0, 0.01);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldAdvanceFramesAndReportSpriteLimit()
    {
        var demo = new Tms9918Demo();
        demo.Reset();
        demo.SetParameter("sprites", 6);
        demo.SetParameter("spacing", 24);

        var before = demo.Snapshot().Frame!.Version;
        demo.Step(3_579_545);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Version.Should().BeGreaterThan(before);
        snapshot.Events.Should().Contain(static e => e.Text.Contains("5S"));
    }
}
