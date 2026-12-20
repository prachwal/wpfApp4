using WpfApp4.Emu.Machines.Svi;
using Xunit;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public sealed class SviPeripheralTests
{
    [Fact]
    public void CassetteMovesOnlyWithMotorAndRestoresPosition()
    {
        SviBus bus = new();
        Assert.True(bus.Cassette.Load([0xA5, 0x5A]));
        bus.Advance(SviBus.ClockHz / 100);
        Assert.Equal(0, bus.Cassette.Capture().BitIndex);
        bus.Out(0x96, 0);
        bus.Advance(SviBus.ClockHz / 1200 + 1);
        var state = bus.CaptureState();
        Assert.True(state.Cassette!.BitIndex > 0);
        bus.Advance(SviBus.ClockHz / 100);
        bus.RestoreState(state);
        Assert.Equal(state.Cassette.BitIndex, bus.Cassette.Capture().BitIndex);
        Assert.True(bus.Cassette.Control("stop"));
        Assert.True(bus.Cassette.Control("rewind"));
        Assert.Equal(0, bus.Cassette.Capture().BitIndex);
    }

    [Fact]
    public void DiskGeometryAndControllerReadFirstAndLaterTracks()
    {
        byte[] bytes = new byte[346112];
        bytes[0] = 0x31;
        bytes[18 * 128] = 0x42;
        SviDiskImage disk = new(bytes, true);
        Assert.Equal(128, disk.ReadSector(0, 0, 1).Length);
        Assert.Equal(256, disk.ReadSector(0, 1, 1).Length);
        Assert.Equal(0x42, disk.ReadSector(0, 1, 1).Span[0]);
        SviBus bus = new();
        bus.SetDiskEnabled(true);
        bus.Fdc.Insert(0, disk);
        bus.Out(0x34, 0x05);
        bus.Out(0x32, 1);
        bus.Out(0x30, 0x80);
        for (int i = 0; i < 1000 && !bus.Fdc.Drq; i++)
            bus.Advance(Math.Min(1000, bus.Fdc.CyclesUntilEvent));
        Assert.True(bus.Fdc.Drq);
        Assert.Equal(0x31, bus.In(0x33));
    }

    [Fact]
    public void PrinterStrobesOnceAndSerialRegistersUseCardAddress()
    {
        SviBus bus = new();
        List<byte> output = [];
        bus.PrinterEnabled = true;
        bus.SerialEnabled = true;
        bus.PrinterByte = output.Add;
        bus.Out(0x10, 0x41);
        bus.Out(0x11, 0);
        bus.Out(0x11, 0);
        Assert.Equal(new byte[] { 0x41 }, output);
        bus.Out(0x2B, 0x80);
        bus.Out(0x28, 20);
        bus.Out(0x29, 0);
        bus.Out(0x2B, 3);
        Assert.Equal(9600, bus.Uart.ChipSettings!.Baud);
    }
}
