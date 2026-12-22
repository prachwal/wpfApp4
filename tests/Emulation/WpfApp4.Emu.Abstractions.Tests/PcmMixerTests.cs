using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class PcmMixerTests
{
    private sealed class Source(int sampleRate = 44_100) : IBufferedAudioStreamSource
    {
        private readonly Queue<short> _samples = new();
        public int SampleRate => sampleRate;
        public int AvailableSamples => _samples.Count;
        public void Add(params short[] samples) { foreach (short sample in samples) _samples.Enqueue(sample); }
        public int ReadSamples(Span<short> destination)
        {
            int count = 0;
            while (count < destination.Length && _samples.TryDequeue(out short sample)) destination[count++] = sample;
            destination[count..].Clear();
            return count;
        }
    }

    [Fact]
    public void Mix_ClampsOnlyAfterSummingAllSources()
    {
        var a = new Source(); var b = new Source(); var c = new Source();
        a.Add(30_000, -30_000, 30_000); b.Add(30_000, -30_000, 30_000); c.Add(-30_000, 30_000, 30_000);
        var mixer = new PcmMixer(0, a, b, c);
        short[] output = new short[3];
        Assert.Equal(3, mixer.ReadSamples(output));
        Assert.Equal([30_000, -30_000, short.MaxValue], output);
    }

    [Fact]
    public void OneSampleBoundary_HoldsAndDiscardsLateSample()
    {
        var a = new Source(); var b = new Source();
        a.Add(10, 20); b.Add(1, 2, 3);
        var mixer = new PcmMixer(0, a, b);
        short[] first = new short[3], second = new short[2];
        Assert.Equal(3, mixer.ReadSamples(first));
        Assert.Equal([11, 22, 23], first);
        a.Add(30, 40, 50); b.Add(4, 5);
        Assert.Equal(2, mixer.ReadSamples(second));
        Assert.Equal([44, 55], second);
        Assert.Equal(0, mixer.Underruns);
    }

    [Fact]
    public void Underrun_DrainsAlignedSamplesThenWaitsForReprime()
    {
        var a = new Source(); var b = new Source();
        a.Add(1, 2, 3, 4); b.Add(1, 2, 3, 4);
        var mixer = new PcmMixer(4, a, b);
        short[] output = new short[3];
        Assert.Equal(3, mixer.ReadSamples(output));
        Assert.Equal(1, mixer.ReadSamples(output));
        Assert.Equal([8, 0, 0], output);
        Assert.Equal(1, mixer.Underruns);
        Assert.Equal(0, a.AvailableSamples);
        a.Add(5, 6); b.Add(5, 6);
        Assert.Equal(0, mixer.ReadSamples(output));
        a.Add(7, 8); b.Add(7, 8);
        Assert.Equal(3, mixer.ReadSamples(output));
        Assert.Equal([10, 12, 14], output);
        mixer.Reset();
        Assert.Equal(0, mixer.Underruns);
        Assert.Equal(0, mixer.ReadSamples(output));
    }

    [Fact]
    public void DifferentSampleRates_AreRejected() => Assert.Throws<ArgumentException>(() => new PcmMixer(0, new Source(), new Source(48_000)));
}
