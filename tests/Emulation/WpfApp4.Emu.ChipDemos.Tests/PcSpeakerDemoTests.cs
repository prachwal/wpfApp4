using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class PcSpeakerDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void SpeakerDemo_ShouldPassFrequencyAndMuteChecks()
    {
        var verdict = new PcSpeakerDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Actual}")));
        verdict.Checks.Should().HaveCount(7);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SpeakerDemo_ShouldProduceInteractiveAudio()
    {
        var demo = new PcSpeakerDemo();
        demo.Reset();
        demo.SetParameter("frequencyHz", 440);
        demo.Step(4_772_727 / 2);
        var samples = demo.Audio!.CopyRecent(22_050);

        WpfApp4.Emu.ChipDemos.Analysis.AudioAnalysis.ZeroCrossingFrequency(samples, 44_100).Should().BeApproximately(440, 3);
        WpfApp4.Emu.ChipDemos.Analysis.AudioAnalysis.Rms(samples).Should().BeGreaterThan(0.1);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SpeakerDemo_ShouldBeSilentWhenDisabled()
    {
        var demo = new PcSpeakerDemo();
        demo.Reset();
        demo.SetParameter("enable", 0);
        demo.Step(4_772_727 / 10);

        WpfApp4.Emu.ChipDemos.Analysis.AudioAnalysis.Rms(demo.Audio!.CopyRecent(4_410)).Should().BeLessThan(0.01);
    }
}
