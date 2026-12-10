using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Demos;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AyDemoTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData("tones", 12)]
    [InlineData("envelopes", 200)]
    [InlineData("tune", 3)]
    public void Demo_ShouldPassAutomaticChecks(string demoId, int expectedChecks)
    {
        ChipDemo demo = demoId switch
        {
            "tones" => new AyTonesDemo(),
            "envelopes" => new AyEnvelopesDemo(),
            _ => new AyTuneDemo(),
        };
        var verdict = demo.RunAuto(CancellationToken.None);

        verdict.Status.Should().Be(VerdictStatus.Passed, string.Join("; ", verdict.Checks.Where(static check => !check.Passed).Select(static check => $"{check.Name}: {check.Expected} / {check.Actual}")));
        verdict.Checks.Should().HaveCount(expectedChecks);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Tune_ShouldEmitAudioAndNoteEvents()
    {
        var demo = new AyTuneDemo();
        demo.Reset();
        demo.Step(AyDemoClock());

        demo.Audio.Should().NotBeNull();
        demo.Audio!.Count.Should().BeGreaterThan(0);
        demo.Snapshot().Events.Should().Contain(static item => item.Source == "Nuta");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Tune_ShouldPlayMelodyWithoutNoiseOnChannelA()
    {
        var demo = new AyTuneDemo();
        demo.Reset();
        demo.Step(AyDemoClock());

        var r = demo.Snapshot().Registers.ToDictionary(static x => x.Name, static x => (int)x.Value);
        var mixer = r["R07"];
        (mixer & 0x01).Should().Be(0, "ton A (melodia) włączony");
        (mixer & 0x08).Should().NotBe(0, "szum na kanale melodii wyłączony");
        (mixer & 0x02).Should().Be(0, "ton B (bas) włączony");
        var periodA = r["R00"] | (r["R01"] << 8);
        periodA.Should().Be((int)Math.Round(1_773_400 / (16 * 329.63)), "pierwsza nuta E4");
        (r["R02"] | (r["R03"] << 8)).Should().Be(periodA * 4, "bas dwie oktawy niżej");
        (r["R0A"] & 0x10).Should().NotBe(0, "perkusja na C z obwiedni, a nie ciągły szum");
    }

    private static long AyDemoClock() => 1_773_400 / 20;
}
