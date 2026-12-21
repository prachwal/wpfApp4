using WpfApp4.Emu.Machines.CreatiVision;
using WpfApp4.Emu.Abstractions.Keyboard;
using Xunit;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class CreatiVisionCartridgeTests
{
    [Fact]
    public void BiosStartsCartridgeThatScansKeyboardThroughPia()
    {
        byte[] bios = new byte[CreatiVisionBus.BiosSize];
        bios[0] = 0x6c; bios[1] = 0xfe; bios[2] = 0xbf;
        bios[0x7fc] = 0x00; bios[0x7fd] = 0xf8;
        byte[] cart = new byte[0x2000];
        byte[] program = [0x78, 0xa9, 0x00, 0x8d, 0x01, 0x10, 0xa9, 0x0f, 0x8d, 0x00, 0x10,
            0xa9, 0x04, 0x8d, 0x01, 0x10, 0xa9, 0x00, 0x8d, 0x03, 0x10,
            0xa9, 0x00, 0x8d, 0x02, 0x10, 0xa9, 0x04, 0x8d, 0x03, 0x10,
            0xa9, 0x0d, 0x8d, 0x00, 0x10, 0xad, 0x02, 0x10, 0x8d, 0x00, 0x02, 0x4c, 0x24, 0x80];
        program.CopyTo(cart, 0);
        cart[0x1ffe] = 0x00; cart[0x1fff] = 0x80;
        var machine = CreatiVisionMachine.Create(bios, cart);
        machine.StepFrame();
        Assert.Equal(0xff, machine.Bus.Read(0x0200));
        Assert.True(machine.Bus.SetPcKey(PcKey.F, PcKeyModifiers.None, true));
        machine.StepFrame();
        Assert.Equal(0, machine.Bus.Read(0x0200) & 2);
        machine.Bus.ReleaseAllKeys();
        machine.StepFrame();
        Assert.Equal(0xff, machine.Bus.Read(0x0200));
    }

    [Theory]
    [InlineData(0x1000, 0x8000, 0xff)]
    [InlineData(0x1000, 0x9000, 1)]
    [InlineData(0x1000, 0xb000, 1)]
    [InlineData(0x1800, 0x8000, 3)]
    [InlineData(0x1800, 0x8800, 3)]
    [InlineData(0x2000, 0xa000, 1)]
    [InlineData(0x2800, 0x4800, 5)]
    [InlineData(0x3000, 0x5000, 5)]
    [InlineData(0x4000, 0x8000, 5)]
    [InlineData(0x4000, 0xa000, 1)]
    [InlineData(0x4800, 0x4000, 9)]
    [InlineData(0x4800, 0xb000, 3)]
    public void MapsCartridgeBanksLikeMame(int size, int address, int expected)
    {
        byte[] image = new byte[size];
        for (int i = 0; i < size; i++) image[i] = (byte)(i / 0x800 + 1);
        CreatiVisionBus bus = new();
        bus.InsertCartridge(image);
        Assert.Equal(expected, bus.Read((ushort)address));
    }
}
