using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class SuperPet6702DemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("protocol"), InlineData("sequence"), InlineData("state")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new SuperPet6702Demo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PairAction_ShouldChangeTheAnswerAndIgnoredWritesAreCounted()
    {
        var demo = new SuperPet6702Demo();
        demo.SelectScenario("sequence");
        demo.Reset();

        demo.SetParameter("pair", 1);
        demo.SetParameter("write", 1); // 0x01 w fazie parzystej: pominięty

        var snapshot = demo.Snapshot();
        snapshot.Registers.Should().Contain(static r => r.Name == "ODPOWIEDŹ" && r.Value == 0xC6);
        snapshot.Events.Should().Contain(static e => e.Text.Contains("pominięty"));
    }
}
