using System.IO;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class AudioToolsTests
{
    [Theory, Trait("Category", "ChipDemos")]
    [InlineData(50)]
    [InlineData(440)]
    [InlineData(4000)]
    public void ZeroCrossingFrequency_ShouldMeasureSine(int frequency)
    {
        var samples = Enumerable.Range(0, 44_100).Select(i => (short)(Math.Sin(Math.Tau * frequency * i / 44_100) * short.MaxValue)).ToArray();

        AudioAnalysis.ZeroCrossingFrequency(samples, 44_100).Should().BeApproximately(frequency, frequency * 0.002);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void DutyCycle_ShouldMeasureSquareWave()
    {
        short[] samples = [100, 100, -100, -100];
        AudioAnalysis.DutyCycle(samples).Should().Be(0.5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Rms_ShouldMatchSineAmplitude()
    {
        var samples = Enumerable.Range(0, 44_100).Select(i => (short)(Math.Sin(Math.Tau * 440 * i / 44_100) * short.MaxValue * 0.4)).ToArray();
        AudioAnalysis.Rms(samples).Should().BeApproximately(0.4 / Math.Sqrt(2), 0.001);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void WavFile_ShouldWritePcmMonoHeader()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            WavFile.Write16(path, [1, -1], 44_100);
            var bytes = File.ReadAllBytes(path);
            System.Text.Encoding.ASCII.GetString(bytes, 0, 4).Should().Be("RIFF");
            BitConverter.ToInt32(bytes, 24).Should().Be(44_100);
            BitConverter.ToInt16(bytes, 22).Should().Be(1);
            BitConverter.ToInt16(bytes, 34).Should().Be(16);
        }
        finally { File.Delete(path); }
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void PcmRing_ShouldReturnSamplesInOrderAndSilenceWhenEmpty()
    {
        var ring = new PcmRing(capacity: 4);
        ring.Write(new short[] { 10, 20, 30 });
        Span<short> destination = stackalloc short[3];

        ring.Read(destination).Should().Be(3);
        destination.ToArray().Should().Equal(10, 20, 30);
        ring.Read(destination).Should().Be(0);
    }

    private static short[] Sine(double frequency, double amplitude, int count = 44_100)
        => Enumerable.Range(0, count).Select(i => (short)(Math.Sin(Math.Tau * frequency * i / 44_100) * short.MaxValue * amplitude)).ToArray();

    [Fact, Trait("Category", "ChipDemos")]
    public void AttenuationDb_ShouldMeasureFilterRatio()
    {
        var low = Sine(440, 0.5);
        var high = Sine(4400, 0.05);
        var mixed = low.Zip(high, static (a, b) => (short)(a + b)).ToArray();

        AudioAnalysis.AttenuationDb(mixed, 44_100, 440, 4400).Should().BeApproximately(20, 0.5);
        AudioAnalysis.AttenuationDb(mixed, 44_100, 4400, 440).Should().BeApproximately(-20, 0.5);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void IsSilent_ShouldSeparateSilenceFromTone()
    {
        AudioAnalysis.IsSilent(new short[512]).Should().BeTrue();
        AudioAnalysis.IsSilent(Sine(440, 0.2)).Should().BeFalse();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void IsClipping_ShouldDetectOverdrivenSine()
    {
        var overdriven = Sine(440, 3).Select(static s => (short)Math.Clamp((int)s * 3, short.MinValue, short.MaxValue)).ToArray();

        AudioAnalysis.IsClipping(overdriven).Should().BeTrue();
        AudioAnalysis.IsClipping(Sine(440, 0.5)).Should().BeFalse();
        AudioAnalysis.ClippedFraction([]).Should().Be(0);
    }
}
