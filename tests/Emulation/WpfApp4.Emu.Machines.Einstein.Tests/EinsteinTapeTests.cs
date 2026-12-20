using WpfApp4.Emu.Machines.Einstein;
using Xunit;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinTapeTests
{
    private static byte[] Wave()
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("RIFF"u8); writer.Write(40); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(44100); writer.Write(88200); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(4);
        writer.Write((short)12000); writer.Write((short)-12000);
        return stream.ToArray();
    }

    [Fact]
    public void PlaybackIsRestrictedTo256AndRestoresOnFreshBus()
    {
        Assert.False(new EinsteinBus().LoadTape(Wave()));
        EinsteinBus bus = new(extended256k: true);
        Assert.True(bus.LoadTape(Wave()));
        Assert.True(bus.TapeControl("play"));
        bus.Out(2, 7); bus.Out(3, 0);
        bus.Out(2, 15);
        Assert.NotEqual(0, bus.In(3) & 0x80);
        bus.Advance(100);
        Assert.Equal(0, bus.In(3) & 0x80);
        EinsteinBusSnapshot state = bus.CaptureState();
        EinsteinBus restored = new(extended256k: true);
        restored.RestoreState(state);
        Assert.True(restored.HasTape);
        Assert.True(restored.IsTapePlaying);
        restored.Advance(100);
        Assert.False(restored.IsTapePlaying);
        Assert.True(restored.TapeControl("rewind"));
        Assert.True(restored.TapeControl("play"));
        Assert.True(restored.TapeControl("eject"));
        Assert.False(restored.HasTape);
    }

    [Fact]
    public void PlaybackAddsPcmAndRejectsInvalidWave()
    {
        EinsteinBus bus = new(extended256k: true);
        Assert.False(bus.LoadTape([1, 2, 3]));
        Assert.True(bus.LoadTape(Wave()));
        Assert.True(bus.TapeControl("play"));
        bus.Advance(200);
        Span<short> samples = stackalloc short[8];
        int count = bus.ReadSamples(samples);
        Assert.True(count > 0);
        Assert.Contains(samples[..count].ToArray(), sample => sample != 0);
    }
}
