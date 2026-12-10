using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class VicIIDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void RasterDemo_ShouldPassAtRasterCompareAndBadLineChecks()
    {
        var verdict = new VicIIRasterDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(12);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SpritesDemo_ShouldPassRenderingCollisionsAndPriority()
    {
        var verdict = new VicIISpritesDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(13);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ModesDemo_ShouldPassTextBitmapEcmAndInvalidModeChecks()
    {
        var verdict = new VicIIModesDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(7);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SpritesDemo_ShouldExposeAFrameWhichAdvances()
    {
        var demo = new VicIISpritesDemo();
        demo.Reset();
        demo.Step(63L * 312);
        var first = demo.Snapshot().Frame!;
        demo.Step(63L * 312);
        var second = demo.Snapshot().Frame!;

        first.Width.Should().Be(384);
        first.Height.Should().Be(272);
        second.Version.Should().BeGreaterThan(first.Version);
    }
}
