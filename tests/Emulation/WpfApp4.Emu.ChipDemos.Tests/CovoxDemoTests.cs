using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class CovoxDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPassAutomaticChecks()
    {
        var verdict = new CovoxDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        verdict.Checks.Should().HaveCount(10);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Interactive_ShouldPlayToneAndCountWrites()
    {
        var demo = new CovoxDemo();
        demo.Reset();
        demo.Step(demo.ClockHz / 20);

        demo.Audio.Should().NotBeNull();
        demo.Audio!.Count.Should().BeGreaterThan(0);
        var snapshot = demo.Snapshot();
        snapshot.Text.Should().Contain("Zapisy");
        snapshot.Traces.Should().Contain(static trace => trace.Name == "audio");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Interactive_StopShouldHaltWrites()
    {
        var demo = new CovoxDemo();
        demo.Reset();
        demo.Step(demo.ClockHz / 50);
        var before = demo.Snapshot().Text;
        demo.SetParameter("play", 0);
        demo.Step(demo.ClockHz / 50);

        demo.Snapshot().Text.Should().Be(before, "przy play=0 nie ma nowych zapisów na 378h (licznik i ostatnia wartość stoją)");
    }
}
