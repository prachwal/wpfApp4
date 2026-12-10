using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class SoundBlasterDemoTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void Demo_ShouldPassAutomaticChecks()
    {
        var verdict = new SoundBlasterDemo().RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        verdict.Checks.Should().HaveCount(20);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Interactive_ShouldPlayBlockAndRaiseEvents()
    {
        var demo = new SoundBlasterDemo();
        demo.Reset();
        demo.SetParameter("play", 1);
        demo.Step(demo.ClockHz / 20);

        demo.Audio.Should().NotBeNull();
        demo.Audio!.Count.Should().BeGreaterThan(0);
        demo.Snapshot().Events.Should().Contain(static item => item.Source == "DMA");
        demo.Snapshot().Text.Should().Contain("tempo 21739 Hz");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Interactive_ShouldPlayToneRightAfterStart()
    {
        // Start interaktywny (Reset + kroki jak ChipDemoRunner) bez wciskania „Odtwórz” ma już grać sinus auto-init.
        var demo = new SoundBlasterDemo();
        demo.Reset();
        for (var i = 0; i < 50; i++) demo.Step(demo.ClockHz / 100);

        var samples = new short[demo.Audio!.Count];
        var count = demo.Audio.Read(samples);
        var tail = samples.AsSpan(count / 2, count / 2);
        WpfApp4.Emu.ChipDemos.Analysis.AudioAnalysis.Rms(tail).Should().BeGreaterThan(0.1);
        // TC=210 → 21 739 Hz, ton 1000 Hz → blok 22 próbek → 988 Hz.
        WpfApp4.Emu.ChipDemos.Analysis.AudioAnalysis.ZeroCrossingFrequency(tail, 44_100).Should().BeApproximately(1_000_000d / 46 / 22, 10);
    }
}
