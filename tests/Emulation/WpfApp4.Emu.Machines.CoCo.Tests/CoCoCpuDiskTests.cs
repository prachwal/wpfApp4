using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoCpuDiskTests
{
    [Theory]
    [InlineData(CoCoBus.CoCoProfile, 0xFF40, 0xFF48, 0x09, 0x29)]
    [InlineData(CoCoBus.Dragon32Profile, 0xFF48, 0xFF40, 0x0C, 0x04)]
    public void LatchSelectsDensityAndRestoresIt(string profile, ushort latch, ushort fdc, byte fm, byte mfm)
    {
        CoCoBus bus = new(profile);
        bus.AttachDiskController(new byte[8192]);
        bus.InsertDisk(0, new TestDisk(0xA5));
        bus.Write(latch, fm);
        var saved = bus.CaptureState();
        bus.Write(latch, mfm);
        Assert.Equal(CoCoBus.ClockHz * 32 / 1_000_000, FirstByteCycles(bus, fdc));
        bus.RestoreState(saved);
        Assert.Equal(CoCoBus.ClockHz * 64 / 1_000_000, FirstByteCycles(bus, fdc));
    }

    private static long FirstByteCycles(CoCoBus bus, ushort fdc)
    {
        bus.Write((ushort)(fdc + 2), 1);
        bus.Write(fdc, 0x80);
        for (int i = 0; i < 1_000_000; i++)
        {
            bus.Advance(1);
            var state = bus.CaptureState().Fdc!;
            if ((state.Status & 2) != 0) return state.CyclesRemaining;
        }
        throw new InvalidOperationException("FDC did not request data.");
    }

    [Fact]
    public void CpuReadsSectorFromSelectedDrive()
    {
        byte[] rom = new byte[16384];
        byte[] program = [0x86, 0x0A, 0xB7, 0xFF, 0x40, 0x86, 0x01, 0xB7, 0xFF, 0x4A,
            0x86, 0x80, 0xB7, 0xFF, 0x48, 0x8E, 0x10, 0x00, 0xC6, 0x00,
            0xB6, 0xFF, 0x48, 0x85, 0x02, 0x27, 0xF9, 0xB6, 0xFF, 0x4B,
            0xA7, 0x80, 0x5A, 0x26, 0xF1, 0x86, 0x01, 0xB7, 0x11, 0x00, 0x20, 0xFE];
        program.CopyTo(rom, 0);
        rom[0x3FFE] = 0x80;
        var machine = CoCoMachine.Create(systemRom: rom);
        machine.Bus.AttachDiskController(new byte[8192]);
        machine.Bus.InsertDisk(0, new TestDisk(0x11));
        machine.Bus.InsertDisk(1, new TestDisk(0xA5));
        for (int i = 0; i < 30 && machine.Bus.Read(0x1100) == 0; i++) machine.StepFrame();
        Assert.Equal(1, machine.Bus.Read(0x1100));
        for (ushort address = 0x1000; address < 0x1100; address++) Assert.Equal(0xA5, machine.Bus.Read(address));
        Assert.Equal(1, machine.Bus.CaptureState().Fdc!.Drive);
        Assert.True(machine.Bus.CaptureState().Fdc!.InterruptRequest);
    }

    private sealed class TestDisk(byte value) : IDiskImage
    {
        public int Tracks => 1;
        public int Sides => 1;
        public int SectorsPerTrack => 1;
        public int SectorSize => 256;
        public bool IsWritable => false;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => Enumerable.Repeat(value, SectorSize).ToArray();
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => throw new NotSupportedException();
    }
}
