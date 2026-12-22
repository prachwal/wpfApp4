using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class PcGamePortTests
{
    [Fact]
    public void OneShots_ShouldExpireIndependentlyAtIbmNominalTimes()
    {
        var port = new PcGamePort(1_000_000);
        port.SetAxes(short.MinValue, 0, short.MaxValue, short.MinValue);
        port.SetButtons(0b0101);
        Assert.Equal(0xA0, port.Read());
        port.Out(0x201, 0);
        Assert.Equal(0xAF, port.Read());
        port.Advance(24);
        Assert.Equal(0xAF, port.Read());
        port.Advance(1);
        Assert.Equal(0xA6, port.Read());
        port.Advance(549);
        Assert.Equal(0xA6, port.Read());
        port.Advance(1);
        Assert.Equal(0xA4, port.Read());
        port.Advance(549);
        Assert.Equal(0xA4, port.Read());
        port.Advance(1);
        Assert.Equal(0xA0, port.Read());
    }

    [Fact]
    public void Write_ShouldRetriggerAndRestoreRemainingTime()
    {
        var port = new PcGamePort(1_000_000);
        port.SetAxes(short.MaxValue, short.MinValue, 0, 0);
        port.Write(0);
        port.Advance(25);
        var state = port.CaptureState();
        port.Write(0xFF);
        Assert.Equal(0xFF, port.Read());
        port.RestoreState(state);
        Assert.Equal(0xFD, port.Read());
        port.Advance(1100);
        Assert.Equal(0xF0, port.Read());
        port.Reset();
        Assert.Equal(0xF0, port.Read());
    }
}
