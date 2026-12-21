using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class Bbc8271Tests
{
    [Fact]
    public void SpecialRegisterSelectsSecondSurface()
    {
        Fdc8271 controller = new();
        controller.Insert(0, new TwoSidedDisk());
        controller.Write(0, 0x3A);
        controller.Write(1, 0x23);
        controller.Write(1, 0x20);
        controller.Write(0, 0x53);
        controller.Write(1, 0);
        controller.Write(1, 0);
        controller.Write(1, 0x21);
        controller.Advance(64);
        Assert.Equal(0x5A, controller.Read(4));
    }

    [Fact]
    public void CpuReadsSectorVia8271NmiAndRestoresTransfer()
    {
        byte[] rom = new byte[16384];
        byte[] nmi = [0x48, 0xAD, 0x80, 0xFE, 0x29, 0x04, 0xF0, 0x0E,
            0xAD, 0x84, 0xFE, 0x9D, 0x00, 0x20, 0xE8, 0xD0, 0x05,
            0xA9, 0xA5, 0x8D, 0x00, 0x21, 0x68, 0x40];
        nmi.CopyTo(rom, 0);
        rom[0x3FFA] = 0; rom[0x3FFB] = 0xC0;
        var machine = BbcMicroMachine.Create(osRom: rom, profile: BbcMicroMachine.ProfileBbcB8271);
        byte[] program = [0xA9, 0x53, 0x8D, 0x80, 0xFE, 0xA9, 0, 0x8D, 0x81, 0xFE,
            0x8D, 0x81, 0xFE, 0xA9, 0x21, 0x8D, 0x81, 0xFE, 0x4C, 0x12, 0x10];
        for (int i = 0; i < program.Length; i++) machine.Bus.Write((ushort)(0x1000 + i), program[i]);
        byte[] sector = Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0xA5)).ToArray();
        machine.InsertDisk(0, new TestDisk(sector));
        machine.Cpu.SetRegister("PC", 0x1000);
        machine.StepFrame();
        var state = machine.Capture();
        for (int i = 0; i < 10 && machine.Bus.Read((ushort)0x2100) != 0xA5; i++) machine.StepFrame();
        Assert.Equal(0xA5, machine.Bus.Read((ushort)0x2100));
        Assert.Equal(sector, Enumerable.Range(0x2000, 256).Select(a => machine.Bus.Read((ushort)a)));
        machine.Restore(state);
        Assert.NotNull(machine.Bus.Fdc8271);
    }

    private sealed class TestDisk(byte[] sector) : IDiskImage
    {
        public int Tracks => 40;
        public int Sides => 1;
        public int SectorsPerTrack => 10;
        public int SectorSize => 256;
        public int FirstSector => 0;
        public bool IsWritable => false;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int number) => sector;
        public void WriteSector(int track, int side, int number, ReadOnlySpan<byte> data) => throw new NotSupportedException();
    }

    private sealed class TwoSidedDisk : IDiskImage
    {
        public int Tracks => 40;
        public int Sides => 2;
        public int SectorsPerTrack => 10;
        public int SectorSize => 256;
        public int FirstSector => 0;
        public bool IsWritable => false;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int number) =>
            Enumerable.Repeat((byte)(side == 1 ? 0x5A : 0), 256).ToArray();
        public void WriteSector(int track, int side, int number, ReadOnlySpan<byte> data) => throw new NotSupportedException();
    }
}
