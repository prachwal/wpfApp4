using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AmigaAgnusDemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("copper-raster")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new AmigaAgnusDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(4);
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
}
