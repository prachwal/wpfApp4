using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class SidVoicesDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPassFrequencyEnvelopeAndWaveformChecks()
    {
        var verdict = new SidVoicesDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(15);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Interactive_ShouldExposeAudioAndGateControls()
    {
        var demo = new SidVoicesDemo();
        demo.Reset();
        demo.Step(100_000);
        demo.SetParameter("gate", 1);

        demo.Audio.Should().NotBeNull();
        demo.Audio!.Count.Should().BeGreaterThan(0);
        demo.Snapshot().Leds.Should().ContainSingle(static led => led.Name == "GATE1" && led.Lit);
    }
}
