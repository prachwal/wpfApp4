using WpfApp4.Emu.Machines.Svi;
using Xunit;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public sealed class Svi80ColumnTests
{
    [Fact]
    public void MapsVramAndCrtcOnlyWhenAttached()
    {
        SviBus bus = new();
        bus.Out(0x58, 1);
        bus.Write(0xf000, 0x42);
        Assert.Equal(0x42, bus.Read(0xf000));
        bus.Set80ColumnRom(new byte[4096]);
        bus.Out(0x58, 1);
        bus.Write(0xf000, 0x31);
        Assert.Equal(0x31, bus.Read(0xf000));
        bus.Out(0x58, 0);
        Assert.Equal(0x42, bus.Read(0xf000));
        bus.Out(0x50, 15);
        bus.Out(0x51, 80);
        Assert.Equal(80, bus.In(0x51));
        bus.Set80ColumnRom(null);
        Assert.False(bus.Use80ColumnDisplay);
    }

    [Fact]
    public void RendersFontAndRestoresSelectionAndVram()
    {
        byte[] font = new byte[4096];
        font[16] = 0x80;
        SviBus bus = new();
        bus.Set80ColumnRom(font);
        bus.Out(0x58, 1);
        bus.Write(0xf000, 1);
        foreach (var (register, value) in new (byte, byte)[] { (1, 80), (6, 24), (9, 7), (10, 32) })
        {
            bus.Out(0x50, register);
            bus.Out(0x51, value);
        }
        bus.Use80ColumnDisplay = true;
        uint[] frame = new uint[SviBus.Column80FrameWidth * SviBus.Column80FrameHeight];
        Assert.True(bus.CopyFrameTo(frame) > 0);
        Assert.Equal(0xffffffffu, frame[16 * SviBus.Column80FrameWidth + 14]);
        var state = bus.CaptureState();
        SviBus restored = new();
        restored.RestoreState(state);
        Assert.True(restored.Use80ColumnDisplay);
        Assert.Equal(1, restored.Read(0xf000));
        Assert.True(restored.CopyFrameTo(frame) > 0);
        restored.Use80ColumnDisplay = false;
        Assert.False(restored.Use80ColumnDisplay);
    }
}
