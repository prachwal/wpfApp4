using Xunit;
using WpfApp4.Emu.Devices.Fdc;
using System.Buffers.Binary;
using System.Text;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinCpuDiskTests
{
    [Fact]
    public void Wd1770StatusReportsMotorAndSpinUp()
    {
        EinsteinBus bus = new();
        bus.Out(0x23, 1);
        bus.Out(0x18, 0x05);
        Assert.Equal(0x81, bus.In(0x18) & 0x81);
        bus.Fdc.Advance(1_000_000);
        Assert.Equal(0xa0, bus.In(0x18) & 0xa1);
        bus.Out(0x23, 0);
        Assert.Equal(0, bus.In(0x18) & 0xa0);
    }

    [Fact]
    public void FdcPortsMirrorAndHighestDriveSelectWins()
    {
        EinsteinBus bus = new();
        bus.Out(0x23, 0x1b);
        Assert.Equal(3, bus.Fdc.SelectedDrive);
        Assert.Equal(1, bus.Fdc.SelectedSide);
        Assert.True(bus.Fdc.MotorOn);
        bus.Out(0x1d, 0x42);
        Assert.Equal(0x42, bus.In(0x19));
        bus.Out(0x23, 0);
        Assert.False(bus.Fdc.MotorOn);
    }

    [Fact]
    public void MountedDskUsesRecordedSectorIds()
    {
        byte[] image = new byte[0x300];
        Encoding.ASCII.GetBytes("MV - CPCEMU Disk-File\r\nDisk-Info\r\n").CopyTo(image, 0);
        image[0x30] = 1; image[0x31] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x32), 0x200);
        Encoding.ASCII.GetBytes("Track-Info\r\n").CopyTo(image, 0x100);
        image[0x114] = 0; image[0x115] = 2;
        image[0x11a] = 0xc1; image[0x122] = 0xc2;
        image.AsSpan(0x200, 128).Fill(0x11);
        image.AsSpan(0x280, 128).Fill(0xa5);
        EinsteinBus bus = new();
        bus.InsertDisk(image);
        bus.Out(0x23, 1);
        bus.Out(0x1a, 0xc2);
        bus.Out(0x18, 0x80);
        List<byte> data = [];
        for (int i = 0; i < 1_000_000 && data.Count < 128; i++)
        {
            bus.Fdc.Advance(1);
            if (bus.Fdc.Drq) data.Add(bus.In(0x1b));
        }
        Assert.Equal(128, data.Count);
        Assert.All(data, value => Assert.Equal(0xa5, value));
        bus.Fdc.Advance(1000);
        bus.Out(0x1a, 0xc3);
        bus.Out(0x18, 0x80);
        for (int i = 0; i < 1_000_000 && !bus.Fdc.InterruptRequest; i++) bus.Fdc.Advance(1);
        Assert.True(bus.Fdc.InterruptRequest);
        Assert.NotEqual(0, bus.In(0x18) & 0x10);
    }

    [Fact]
    public void CpuReadsSectorFromSelectedDrive()
    {
        byte[] rom = new byte[EinsteinBus.RomSize];
        byte[] program = [0xF3, 0x3E, 0x02, 0xD3, 0x23, 0x3E, 0x01, 0xD3, 0x1A,
            0x3E, 0x80, 0xD3, 0x18, 0x21, 0x00, 0x80, 0x06, 0x80,
            0xDB, 0x18, 0xE6, 0x02, 0x28, 0xFA, 0xDB, 0x1B, 0x77, 0x23, 0x10, 0xF4, 0x76];
        program.CopyTo(rom, 0);
        var machine = EinsteinMachine.Create(rom);
        machine.Bus.Fdc.Insert(0, new TestDisk(0x11));
        machine.Bus.Fdc.Insert(1, new TestDisk(0xA5));
        for (int i = 0; i < 30 && !machine.Cpu.Halted; i++) machine.StepFrame();
        Assert.True(machine.Cpu.Halted, $"PC={machine.Cpu.ProgramCounter:X} state={machine.Bus.Fdc.CaptureState()}");
        Assert.Equal(1, machine.Bus.Fdc.SelectedDrive);
        for (ushort address = 0x8000; address < 0x8080; address++) Assert.Equal(0xA5, machine.Bus.Read(address));
        Assert.True(machine.Bus.Fdc.InterruptRequest);
    }

    private sealed class TestDisk(byte value) : IDiskImage
    {
        public int Tracks => 1;
        public int Sides => 1;
        public int SectorsPerTrack => 1;
        public int SectorSize => 128;
        public bool IsWritable => false;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => Enumerable.Repeat(value, SectorSize).ToArray();
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => throw new NotSupportedException();
    }
}
