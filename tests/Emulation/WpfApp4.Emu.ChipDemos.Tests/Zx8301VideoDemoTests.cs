using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Zx8301VideoDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("mode4"), InlineData("mode8"), InlineData("flash"), InlineData("control")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new Zx8301VideoDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ModeChoice_ShouldChangeTheFrameResolutionAndStatusRegister()
    {
        var demo = new Zx8301VideoDemo();
        demo.SelectScenario("mode8");
        demo.Reset();
        demo.Snapshot().Frame!.Resolution.Should().Be((512, 256));

        demo.SetParameter("mode", 1);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Resolution.Should().Be((256, 256));
        snapshot.Registers.Should().Contain(static r => r.Name == "MC_STAT" && r.Value == 0x08);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void BlankAndScreenToggles_ShouldChangeTheFrame()
    {
        var demo = new Zx8301VideoDemo();
        demo.SelectScenario("control");
        demo.Reset();
        var normal = demo.Snapshot().Frame!.Pixels;

        demo.SetParameter("screen", 1);
        var second = demo.Snapshot().Frame!.Pixels;
        second.Should().NotEqual(normal);

        demo.SetParameter("blank", 1);
        demo.Snapshot().Frame!.Pixels.Distinct().Should().ContainSingle().Which.Should().Be(0xFF000000u);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void FlashPattern_ShouldChangeThePictureAfter25Frames()
    {
        var demo = new Zx8301VideoDemo();
        demo.SelectScenario("flash");
        demo.Reset();
        demo.SetParameter("mode", 1);
        demo.SetParameter("pattern", 2);
        var before = demo.Snapshot().Frame!.Pixels;

        demo.SetParameter("frames", 25);
        demo.SetParameter("run", 1);

        demo.Snapshot().Frame!.Pixels.Should().NotEqual(before);
        demo.Snapshot().Events.Should().Contain(static e => e.Text.Contains("odwrócona"));
    }
}
