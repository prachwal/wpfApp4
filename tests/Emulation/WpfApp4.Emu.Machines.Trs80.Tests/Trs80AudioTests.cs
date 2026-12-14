using WpfApp4.Emu.Machines.Trs80;

namespace WpfApp4.Emu.Machines.Trs80.Tests;

public sealed class Trs80AudioTests
{
    [Theory]
    [InlineData(0x01, 16384)]
    [InlineData(0x02, -16384)]
    [InlineData(0x00, 0)]
    [InlineData(0x03, 0)]
    public void PortLatchMapsToApproximatePcm(byte latch, short expected)
    {
        Trs80CassettePort port = new();
        port.SetAudioEnabled(true);
        port.Write(latch);
        port.Advance(41);

        short[] sample = new short[1];
        Assert.Equal(1, port.ReadSamples(sample));
        Assert.Equal(expected, sample[0]);
    }

    [Fact]
    public void SampleCadencePreservesCycleRemainder()
    {
        Trs80CassettePort port = new();
        port.SetAudioEnabled(true);
        short[] samples = new short[2];

        port.Advance(40);
        Assert.Equal(0, port.ReadSamples(samples));
        port.Advance(1);
        Assert.Equal(1, port.ReadSamples(samples));
        port.Advance(40);
        Assert.Equal(1, port.ReadSamples(samples));
    }

    [Fact]
    public void ResetClearsAudioPhaseAndPendingBuffer()
    {
        Trs80CassettePort port = new();
        port.SetAudioEnabled(true);
        port.Write(0x01);
        port.Advance(41);

        port.Reset();

        short[] samples = new short[1];
        Assert.Equal(0, port.ReadSamples(samples));
        Assert.Equal((short)0, samples[0]);
    }

    [Fact]
    public void FullAudioBufferDropsNewestSamplesWithoutGrowingStorage()
    {
        Trs80CassettePort port = new();
        port.SetAudioEnabled(true);
        port.Write(0x01);
        port.Advance(Trs80Machine.ClockHz);
        port.Write(0x02);
        port.Advance(41);

        short[] samples = new short[8192];
        Assert.Equal(8191, port.ReadSamples(samples));
        Assert.All(samples[..8191], sample => Assert.Equal((short)16384, sample));
        port.Advance(40);
        port.Advance(1);
        Assert.Equal(1, port.ReadSamples(samples));
        Assert.Equal((short)-16384, samples[0]);
    }
}
