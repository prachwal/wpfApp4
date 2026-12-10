using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class LisaMmuDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("segments"), InlineData("access"), InlineData("limits"), InlineData("contexts")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new LisaMmuDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SetSegmentAndTranslate_ShouldRecordPhysicalAddress()
    {
        var demo = new LisaMmuDemo();
        demo.Reset();
        demo.SetParameter("segment", 1); demo.SetParameter("sor", 0x200); demo.SetParameter("type", 4); demo.SetParameter("limit", 0);
        demo.SetParameter("setseg", 1);
        demo.SetParameter("address", 0x24000);
        demo.SetParameter("translate", 1);

        demo.Snapshot().Events[^1].Text.Should().Contain("adres fizyczny 0x044000");
        demo.Snapshot().Registers.Single(static r => r.Name == "SOR").Text.Should().Be("0x0200");
    }
}
