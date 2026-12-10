using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AdLibOpl2DemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPassAutomaticChecks()
    {
        var verdict = new AdLibOpl2Demo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        verdict.Checks.Should().HaveCount(29);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Interactive_ShouldEmitAudioAndKeyEvents()
    {
        var demo = new AdLibOpl2Demo();
        demo.Reset();
        demo.Step(demo.ClockHz / 20);
        demo.SetParameter("gate", 0);

        demo.Audio.Should().NotBeNull();
        demo.Audio!.Count.Should().BeGreaterThan(0);
        demo.Snapshot().Events.Should().Contain(static item => item.Source == "OPL2");
        demo.Snapshot().Registers.Should().Contain(static register => register.Name == "$A0");
    }
}
