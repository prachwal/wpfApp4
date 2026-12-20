using WpfApp4.Emu.Machines.Svi;
using Xunit;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public sealed class SviTapeRecordingTests
{
    [Fact]
    public void RecordsPortCOnlyWhileMotorRunsIncludingBitCommands()
    {
        SviBus bus = new();
        bus.TapeRecorder.Start();
        bus.Out(0x9a, 0x30);
        bus.Advance(1000);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Out(0x9b, 0x08); // Reset PC4, motor on.
        bus.Advance(1000);
        bus.Out(0x9b, 0x0a); // Reset PC5.
        bus.Advance(1000);
        var state = bus.CaptureState();
        var recording = bus.TapeRecorder.Capture();
        Assert.Equal(2000, recording.Cycles);
        Assert.True(recording.Edges[0].Level);
        Assert.False(recording.Edges[1].Level);
        bus.Advance(1000);
        bus.RestoreState(state);
        Assert.Equal(2000, bus.TapeRecorder.Capture().Cycles);
    }
}
