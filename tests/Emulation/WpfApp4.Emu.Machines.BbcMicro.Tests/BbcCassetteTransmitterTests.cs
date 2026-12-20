using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcCassetteTransmitterTests
{
    [Fact]
    public void EncodesStartDataAndStopAndRestoresMidPulse()
    {
        BbcCassetteTransmitter transmitter = new();
        transmitter.Enqueue(0x01, 0x14); // 8N1
        var bits = transmitter.Capture().Bits;
        Assert.False(bits[0]);
        Assert.True(bits[1]);
        Assert.False(bits[2]);
        Assert.True(bits[9]);
        Assert.Equal(10, bits.Length);
        transmitter.Advance(500, (_, _) => { });
        var state = transmitter.Capture();
        List<(long, bool)> first = [];
        transmitter.Advance(20_000, (cycles, level) => first.Add((cycles, level)));
        transmitter.Restore(state);
        List<(long, bool)> second = [];
        transmitter.Advance(20_000, (cycles, level) => second.Add((cycles, level)));
        Assert.Equal(first, second);
    }

    [Fact]
    public void RecordingRequiresCassetteMotor()
    {
        BbcMicroBus bus = new();
        bus.StartTapeRecording();
        bus.Advance(2000);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Write(0xFE10, 0x80);
        bus.Advance(2000);
        Assert.True(bus.TapeRecorder.HasSignal);
        Assert.NotEmpty(bus.TapeRecorder.Capture().Edges);
    }
}
