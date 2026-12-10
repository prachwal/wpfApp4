using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class IdeControllerDemoTests
{
    private static string Failures(DemoVerdict verdict) => string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")) + verdict.Error;

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("at-wd1003")]
    [InlineData("xt-ide")]
    public void Scenario_ShouldPass(string scenario)
    {
        var verdict = new IdeControllerDemo().RunScenario(scenario, CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, Failures(verdict));
        verdict.Checks.Should().HaveCountGreaterThanOrEqualTo(10);
    }

    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(0, "AT WD1003")]
    [InlineData(1, "XT-IDE")]
    public void IdentifyAction_ShouldReportGeometryOnBothControllers(int controller, string name)
    {
        var demo = new IdeControllerDemo();
        demo.Reset();
        demo.SetParameter("controller", controller);
        demo.SetParameter("identify", 1);

        demo.Snapshot().Text.Should().Be($"{name}: IDENTIFY: 20 cyl, 4 głowic, 17 sekt./ścieżkę, 1360 sektorów");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void WriteThenRead_ShouldRoundTripAndLogEvents()
    {
        var demo = new IdeControllerDemo();
        demo.SelectScenario("xt-ide");
        demo.SetParameter("write", 1);
        demo.SetParameter("read", 1);

        var snapshot = demo.Snapshot();
        snapshot.Text.Should().Contain("READ 1 sektorów od C3 H2 S5").And.Contain("pierwszy bajt C3");
        snapshot.Events.Count(static e => e.Source == "IDE").Should().Be(2);
    }
}
