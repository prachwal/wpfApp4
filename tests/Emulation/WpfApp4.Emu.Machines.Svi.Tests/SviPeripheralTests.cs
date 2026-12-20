using WpfApp4.Emu.Machines.Svi;
using Xunit;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public sealed class SviPeripheralTests
{
    [Fact]
    public void CpuReadsSelectedDiskSectorThroughMappedPorts()
    {
        byte[] program = [
            0x3E, 0x0A, 0xD3, 0x34, 0x3E, 0x01, 0xD3, 0x32,
            0x21, 0x00, 0xC0, 0x06, 0x80, 0x3E, 0x80, 0xD3, 0x30,
            0xDB, 0x34, 0x07, 0x30, 0xFB, 0xDB, 0x33, 0x77, 0x23, 0x10, 0xF5,
            0xDB, 0x34, 0xE6, 0x40, 0x28, 0xFA, 0x32, 0x80, 0xC0,
            0xDB, 0x30, 0x32, 0x81, 0xC0, 0x76];
        byte[] disk = new byte[172032];
        byte[] expected = Enumerable.Range(0, 128).Select(i => (byte)(i ^ 0xA5)).ToArray();
        expected.CopyTo(disk, 0);
        SviMachine machine = SviMachine.Create(biosRom: program);
        machine.Bus.SetDiskEnabled(true);
        machine.Bus.Fdc.Insert(0, new SviDiskImage(new byte[172032], false));
        machine.Bus.Fdc.Insert(1, new SviDiskImage(disk, false));
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Assert.Equal(expected, Enumerable.Range(0xC000, 128).Select(a => machine.Bus.Read((ushort)a)));
        Assert.Equal(0x40, machine.Bus.Read(0xC080));
        Assert.Equal(0, machine.Bus.Read(0xC081) & 0x1D);
        Assert.Equal(1, machine.Bus.Fdc.SelectedDrive);
        Assert.False(machine.Bus.Fdc.InterruptRequest);
    }

    [Fact]
    public void CassetteMovesOnlyWithMotorAndRestoresPosition()
    {
        SviBus bus = new();
        Assert.True(bus.Cassette.Load([0xA5, 0x5A]));
        Assert.Equal(0, bus.In(0x98) & 0x40);
        bus.Advance(SviBus.ClockHz / 100);
        Assert.Equal(0, bus.Cassette.Capture().BitIndex);
        bus.Out(0x96, 0);
        bus.Advance(SviBus.ClockHz / 900 + 1);
        var state = bus.CaptureState();
        Assert.True(state.Cassette!.BitIndex > 0);
        bus.Advance(SviBus.ClockHz / 100);
        bus.RestoreState(state);
        Assert.Equal(state.Cassette.BitIndex, bus.Cassette.Capture().BitIndex);
        Assert.True(bus.Cassette.Control("stop"));
        Assert.Equal(0x40, bus.In(0x98) & 0x40);
        Assert.True(bus.Cassette.Control("rewind"));
        Assert.Equal(0, bus.Cassette.Capture().BitIndex);
    }

    [Fact]
    public void CassetteUsesLongAndShortPulsesAndFullPilot()
    {
        SviCassetteDeck tape = new();
        byte[] image = [.. Enumerable.Repeat((byte)0x55, 16), 0x7f, 0x80];
        Assert.True(tape.Load(image));
        tape.Advance(SviBus.ClockHz / 1800, true);
        Assert.False(tape.InputHigh);
        Assert.Equal(0, tape.Capture().BitIndex);
        tape.Advance(SviBus.ClockHz / 1200, true);
        Assert.Equal(2, tape.Capture().BitIndex);
        tape.Advance(SviBus.ClockHz * 10L, true);
        Assert.False(tape.Playing);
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
