using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordJoystickTests
{
    [Theory]
    [InlineData(JoystickButtons.Right, 1)]
    [InlineData(JoystickButtons.Up, 2)]
    [InlineData(JoystickButtons.Left, 4)]
    [InlineData(JoystickButtons.Down, 8)]
    public void DirectionsOccupySeparateNibbles(JoystickButtons direction, int bit)
    {
        var bus = new SordM5Bus();
        bus.SetJoystick(1, direction);
        bus.SetJoystick(2, direction);
        Assert.Equal(bit | (bit << 4), bus.In(0x37));
        Assert.Equal(bit | (bit << 4), bus.In(0x3f));
        bus.SetJoystick(1, JoystickButtons.None);
        Assert.Equal(bit << 4, bus.In(0x37));
    }

    [Fact]
    public void SerialAndPrinterPortsRespectAddressMirrors()
    {
        var bus = new SordM5Bus();
        bus.Out(0x4f, 0x5a);
        byte? printed = null;
        bus.PrinterByteWritten += value => printed = value;
        bus.Out(0x5f, 1);
        bus.Out(0x50, 0);
        Assert.Equal((byte)0x5a, printed);
        bus.SetSi5Attached(true);
        bus.Out(0x6f, 0x4d);
        Assert.Equal(bus.In(0x61), bus.In(0x6f));
    }
}
