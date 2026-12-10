using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class SidAdvancedDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("filter", 12)]
    [InlineData("digi", 3)]
    [InlineData("pots", 9)]
    public void Demo_ShouldPassItsAutomaticChecks(string demo, int checkCount)
    {
        ChipDemo subject = demo switch
        {
            "filter" => new SidFilterDemo(),
            "digi" => new SidDigiDemo(),
            _ => new SidPotsDemo(),
        };
        var verdict = subject.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(checkCount);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PotsDemo_ShouldLatchSimulatedPadAxes()
    {
        var demo = new SidPotsDemo();
        demo.Reset();
        demo.SetPad(new DemoPad(true, default, -1, 1));
        demo.Step(512);

        demo.Snapshot().Registers.Select(static register => register.Value).Should().Equal(0, 255);
    }
}
