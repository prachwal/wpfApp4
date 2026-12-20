using WpfApp4.Emu.Machines.SordM5;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordM5CassetteRecordingTests
{
    [Fact]
    public void RecordingUsesMicAndIgnoresStoppedMotor()
    {
        SordM5Bus bus = new();
        bus.TapeRecorder.Start();
        bus.Out(0x50, 1); bus.Advance(1000);
        bus.Out(0x50, 3); bus.Advance(1000);
        bus.Out(0x50, 2); bus.Advance(1000);
        bus.Out(0x50, 0); bus.Advance(1000);
        var state = bus.CaptureState();
        Assert.Equal(2000, state.Recording!.Cycles);
        Assert.Equal(2, state.Recording.Edges.Length);
        bus.TapeRecorder.Stop();
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
    }
}
