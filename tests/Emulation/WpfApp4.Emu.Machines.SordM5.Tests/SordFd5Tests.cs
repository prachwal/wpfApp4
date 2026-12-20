using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordFd5Tests
{
    [Fact]
    public void BoardMapsRomRamAndControllerPorts()
    {
        byte[] rom = new byte[0x4000];
        rom[0x100] = 0x42;
        SordFd5 board = new(rom);
        board.Write(0x100, 0x11);
        board.Write(0x4000, 0x77);
        Assert.Equal(0x42, board.Read(0x100));
        Assert.Equal(0x77, board.Read(0x4000));
        Assert.Equal(0x80, board.In(0));
        board.Out(0x40, 0);
        Assert.True(board.Fdc.MotorOn);
        board.Advance(32);
        Assert.True(board.Fdc.MotorOn);
    }

    [Fact]
    public void HostPortsArePresentOnlyWhenBoardIsAttached()
    {
        SordM5Bus bus = new();
        Assert.Equal(0xFF, bus.In(0x70));
        bus.AttachFd5(new byte[0x4000]);
        bus.Out(0x73, 0x80);
        bus.Out(0x70, 0x55);
        Assert.Equal(0x55, bus.Fd5!.In(0x10));
        bus.DetachFd5();
        Assert.Equal(0xFF, bus.In(0x70));
    }
}
