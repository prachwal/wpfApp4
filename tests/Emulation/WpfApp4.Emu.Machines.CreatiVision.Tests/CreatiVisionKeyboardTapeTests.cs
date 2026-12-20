using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.CreatiVision;
using Xunit;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class CreatiVisionKeyboardTapeTests
{
    [Fact]
    public void PiaReadsSelectedKeyboardBankAndReleasesKey()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x1000, 0x0f);
        bus.Write(0x1001, 0x04);
        bus.Write(0x1002, 0x00);
        bus.Write(0x1003, 0x04);
        bus.Write(0x1000, 0x0d); // PA1 selects player 1 hand controller.
        Assert.Equal(0xff, bus.Read(0x1002));
        Assert.True(bus.SetPcKey(PcKey.F, PcKeyModifiers.None, true));
        Assert.Equal(0, bus.Read(0x1002) & 2);
        bus.Write(0x1000, 0x07); // PA3 selects player 2 hand controller.
        Assert.Equal(0xff, bus.Read(0x1002));
        bus.Write(0x1000, 0x0d);
        bus.ReleaseAllKeys();
        Assert.Equal(0xff, bus.Read(0x1002));
    }

    [Fact]
    public void RecorderFollowsMotorAndRestoresPosition()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x1000, 0xc0);
        bus.Write(0x1001, 0x04);
        bus.TapeRecorder.Start();
        bus.Write(0x1000, 0x40);
        bus.Advance(1000);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Write(0x1000, 0x00);
        bus.Advance(1000);
        var state = bus.CaptureState();
        bus.Write(0x1000, 0x80);
        bus.Advance(1000);
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
        Assert.Equal(1000, bus.TapeRecorder.Capture().Cycles);
    }
}
