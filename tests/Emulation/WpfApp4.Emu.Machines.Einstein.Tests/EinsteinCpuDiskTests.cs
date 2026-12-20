using Xunit;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinCpuDiskTests
{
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
