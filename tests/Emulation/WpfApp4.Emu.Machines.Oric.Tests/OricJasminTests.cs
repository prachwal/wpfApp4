using WpfApp4.Emu.Machines.Oric;
using Xunit;

namespace WpfApp4.Emu.Machines.Oric.Tests;

public sealed class OricJasminTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MapsRomOverlayAndRestoresState(bool is48k)
    {
        byte[] basic = new byte[0x4000];
        basic[0] = 0x11;
        byte[] jasmin = new byte[0x800];
        jasmin[0] = 0x22;
        OricBus bus = new(basic, is48k: is48k);
        bus.SetJasminRom(jasmin);

        Assert.Equal(0x11, bus.Read(0xC000));
        bus.Write(0x03FB, 1);
        Assert.Equal(0x22, bus.Read(0xF800));
        bus.Write(0xC000, 0x77);
        bus.Write(0x03FA, 1);
        bus.Write(0xF800, 0x55);
        bus.Write(0x03F8, 1);
        bus.Write(0x03FF, 0);
        Assert.Equal(3, bus.Fdc.SelectedDrive);
        Assert.Equal(1, bus.Fdc.SelectedSide);
        var state = bus.CaptureState();

        bus.Write(0x03FA, 0);
        Assert.Equal(0x22, bus.Peek(0xF800));
        bus.Write(0x03FB, 0);
        Assert.Equal(0x11, bus.Read(0xC000));
        bus.RestoreState(state);
        Assert.Equal(0x77, bus.Read(0xC000));
        Assert.Equal(0x55, bus.Read(0xF800));
        Assert.Equal(3, bus.Fdc.SelectedDrive);
        Assert.Equal(1, bus.Fdc.SelectedSide);
        bus.SetJasminRom(null);
        Assert.False(bus.JasminAttached);
    }

    [Fact]
    public void PeekDoesNotAcknowledgeControllerInterrupt()
    {
        OricBus bus = new();
        bus.SetJasminRom(new byte[0x800]);
        bus.Write(0x03F4, 0xD8);
        Assert.True(bus.Fdc.InterruptRequest);
        _ = bus.Peek(0x03F4);
        Assert.True(bus.Fdc.InterruptRequest);
        _ = bus.Read(0x03F4);
        Assert.False(bus.Fdc.InterruptRequest);
    }
}
