using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoCpuDiskTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DragonWaitsForSectorCrcBeforeInterrupt(bool write)
    {
        CoCoBus bus = new(CoCoBus.Dragon32Profile);
        bus.AttachDiskController(new byte[8192]);
        bus.InsertDisk(0, new WritableDisk());
        bus.Write(0xff48, 0x04);
        bus.Write(0xff42, 1);
        bus.Write(0xff40, write ? (byte)0xa0 : (byte)0x80);
        int transferred = 0;
        for (int i = 0; i < 100_000 && transferred < 256; i++)
        {
            bus.Advance(1);
            if ((bus.Read(0xff40) & 2) == 0) continue;
            if (write) bus.Write(0xff43, (byte)transferred);
            else _ = bus.Read(0xff43);
            transferred++;
        }
        Assert.Equal(256, transferred);
        var pending = bus.CaptureState();
        Assert.True(pending.Fdc!.CompletionPending);
        Assert.False(pending.Fdc.InterruptRequest);
        bus.Advance(1000);
        Assert.True(bus.CaptureState().Fdc!.InterruptRequest);
        bus.RestoreState(pending);
        bus.Advance(1000);
        Assert.True(bus.CaptureState().Fdc!.InterruptRequest);
    }

    [Fact]
    public void DragonDrqSignalsFirqWithoutCpuReadingTheBus()
    {
        CoCoBus bus = new(CoCoBus.Dragon32Profile);
        bool firq = false;
        bus.AttachCpu(new InterruptProbe(), value => firq = value);
        bus.AttachDiskController(new byte[8192]);
        bus.InsertDisk(0, new TestDisk(0xa5));
        bus.Write(0xff23, 0x07); // CB1 rising edge, interrupt enabled.
        bus.Write(0xff48, 0x04);
        bus.Write(0xff42, 1);
        bus.Write(0xff40, 0x80);
        bus.Advance(2000);
        Assert.True(firq);
        _ = bus.Read(0xff42); // Reading the FDC sector register leaves DRQ asserted.
        _ = bus.Read(0xff22); // PIA port B acknowledges CB1.
        Assert.False(firq);
    }

    private sealed class InterruptProbe : IInterruptible
    {
        public int Nmis { get; private set; }
        public void SetIrq(bool asserted) { }
        public void RaiseNmi() => Nmis++;
    }

    [Theory]
    [InlineData(CoCoBus.CoCoProfile, 0xFF40, 0xFF48, 0x29)]
    [InlineData(CoCoBus.Dragon32Profile, 0xFF48, 0xFF40, 0x24)]
    public void InterruptUsesBitFiveAndSectorWritesRoundTrip(string profile, ushort latch, ushort fdc, byte enabled)
    {
        CoCoBus bus = new(profile);
        InterruptProbe cpu = new();
        bus.AttachCpu(cpu);
        bus.AttachDiskController(new byte[8192]);
        WritableDisk disk = new();
        bus.InsertDisk(0, disk);
        bus.Write(latch, enabled);
        bus.Write(fdc, 0xD8);
        Assert.Equal(1, cpu.Nmis);
        _ = bus.Read(fdc);
        bus.Write(fdc, 0xA0);
        for (int i = 0; i < 256; i++)
        {
            WaitForData(bus, fdc);
            bus.Write((ushort)(fdc + 3), (byte)(i ^ 0xA5));
        }
        if (profile == CoCoBus.Dragon32Profile) bus.Advance(1000);
        Assert.Equal(2, cpu.Nmis);
        _ = bus.Read(fdc);
        bus.Write(fdc, 0x80);
        for (int i = 0; i < 256; i++)
        {
            WaitForData(bus, fdc);
            Assert.Equal((byte)(i ^ 0xA5), bus.Read((ushort)(fdc + 3)));
        }
        if (profile == CoCoBus.Dragon32Profile) bus.Advance(1000);
        Assert.Equal(3, cpu.Nmis);
    }

    private static void WaitForData(CoCoBus bus, ushort fdc)
    {
        for (int i = 0; i < 100_000; i++)
        {
            if ((bus.Read(fdc) & 2) != 0) return;
            bus.Advance(1);
        }
        throw new InvalidOperationException("FDC did not request data.");
    }

    [Fact]
    public void CoCoHaltWaitsForDrqOrInterrupt()
    {
        byte[] rom = new byte[16384];
        byte[] program = [0x86, 0x89, 0xB7, 0xFF, 0x40, 0x86, 0x5A, 0xB7, 0x10, 0x00, 0x20, 0xFE];
        program.CopyTo(rom, 0);
        rom[0x3FFE] = 0x80;
        CoCoMachine machine = CoCoMachine.Create(systemRom: rom);
        machine.Bus.AttachDiskController(new byte[8192]);
        _ = machine.Machine.Run(100, CancellationToken.None);
        Assert.True(machine.Bus.DiskCpuHalted);
        Assert.Equal(0, machine.Bus.Read(0x1000));
        machine.Bus.Write(0xFF48, 0xD8);
        _ = machine.Machine.Run(100, CancellationToken.None);
        Assert.False(machine.Bus.DiskCpuHalted);
        Assert.Equal(0x5A, machine.Bus.Read(0x1000));
    }

    [Fact]
    public void CoCoCpuReadsWholeSectorUsingHaltForEachByte()
    {
        byte[] rom = new byte[16384];
        byte[] program = [0x86, 0x09, 0xB7, 0xFF, 0x40, 0x86, 0x01, 0xB7, 0xFF, 0x4A,
            0x86, 0x80, 0xB7, 0xFF, 0x48, 0x86, 0x89, 0xB7, 0xFF, 0x40,
            0x8E, 0x10, 0x00, 0xC6, 0x00, 0xB6, 0xFF, 0x4B, 0xA7, 0x80, 0x5A, 0x26, 0xF8,
            0x86, 0x5A, 0xB7, 0x12, 0x00, 0x20, 0xFE];
        program.CopyTo(rom, 0);
        rom[0x3FFE] = 0x80;
        CoCoMachine machine = CoCoMachine.Create(systemRom: rom);
        machine.Bus.AttachDiskController(new byte[8192]);
        WritableDisk disk = new();
        byte[] expected = Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0xA5)).ToArray();
        disk.WriteSector(0, 0, 1, expected);
        machine.Bus.InsertDisk(0, disk);
        _ = machine.Machine.Run(100_000, CancellationToken.None);
        Assert.Equal(0x5A, machine.Bus.Read(0x1200));
        Assert.Equal(expected, Enumerable.Range(0x1000, 256).Select(a => machine.Bus.Read((ushort)a)));
    }

    private sealed class WritableDisk : IDiskImage
    {
        private readonly byte[] _sector = new byte[256];
        public int Tracks => 1;
        public int Sides => 1;
        public int SectorsPerTrack => 1;
        public int SectorSize => 256;
        public bool IsWritable => true;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _sector;
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(_sector);
    }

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
