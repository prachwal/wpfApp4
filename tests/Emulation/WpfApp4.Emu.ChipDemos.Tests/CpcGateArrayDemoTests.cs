using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class CpcGateArrayDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("modes"), InlineData("palette"), InlineData("split"), InlineData("interrupt"), InlineData("rom")]
    public void Scenario_ShouldPassItsChecks(string scenario)
    {
        var verdict = new CpcGateArrayDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static c => !c.Passed).Select(static c => $"{c.Name}: {c.Actual}")) + verdict.Error);
        verdict.Checks.Count.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ModeChoice_ShouldChangeTheResolutionAndTheRegister()
    {
        var demo = new CpcGateArrayDemo();
        demo.SelectScenario("modes");
        demo.Reset();
        demo.Snapshot().Frame!.Resolution.Should().Be((320, 200));

        demo.SetParameter("mode", 2);

        var snapshot = demo.Snapshot();
        snapshot.Frame!.Resolution.Should().Be((640, 200));
        snapshot.Registers.Should().Contain(static r => r.Name == "RMR" && (r.Value & 3) == 2);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SetInk_ShouldRecolourThePenAndLogAnEvent()
    {
        var demo = new CpcGateArrayDemo();
        demo.SelectScenario("palette");
        demo.Reset();
        demo.SetParameter("pen", 1);
        demo.SetParameter("color", 24);

        demo.SetParameter("setink", 1);

        var snapshot = demo.Snapshot();
        snapshot.Registers.Should().Contain(static r => r.Name == "PIÓRO 1" && r.Value == 24);
        snapshot.Events.Should().Contain(static e => e.Source == "Gate Array");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Step_ShouldAdvanceTheFrameWhileRunning()
    {
        var demo = new CpcGateArrayDemo();
        demo.SelectScenario("split");
        demo.Reset();
        demo.SetParameter("split", 1);
        var version = demo.Snapshot().Frame!.Version;

        demo.Step(2 * 312 * 64);

        demo.Snapshot().Frame!.Version.Should().BeGreaterThan(version);
    }
}
