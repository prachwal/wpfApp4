using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000StorageTests
{
    [Fact]
    public void GuestBootsSectorThroughDmaAndRestoresMidTransfer()
    {
        byte[] ipl = new byte[X68000Profile.IplRomBytes];
        ipl[0x10001] = 8; ipl[0x10006] = 1;
        List<byte> program = [];
        void WriteByte(uint address, byte value)
        {
            program.AddRange([0x13, 0xFC, 0, value, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address]);
        }
        WriteByte(0xE94007, 0x80); // motor
        WriteByte(0xE84005, 0x82); WriteByte(0xE84006, 4); // device to memory, external request, increment MAR
        WriteByte(0xE8400A, 2); WriteByte(0xE8400B, 0); // 512 bytes
        WriteByte(0xE8400D, 2); // $020000
        WriteByte(0xE84007, 0x88); // start and interrupt enable
        WriteByte(0xE9C001, 4); WriteByte(0xE9C003, 0x60);
        foreach (byte value in new byte[] { 0x46, 0, 0, 0, 1, 2, 1, 0x1B, 0xFF }) WriteByte(0xE94003, value);
        // Poll DMA completion, then execute the loaded boot sector.
        program.AddRange([0x4A, 0x39, 0x00, 0xE8, 0x40, 0x00, 0x6A, 0xF8, 0x4E, 0xF9, 0x00, 0x02, 0x00, 0x00]);
        program.CopyTo(ipl, 0x10100);
        TestDisk disk = new();
        byte[] boot = [0x33, 0xFC, 0xBE, 0xEF, 0x00, 0x03, 0x00, 0x00, 0x60, 0xFE];
        boot.CopyTo(disk.Data, 0);
        X68000Machine machine = X68000Machine.Create(X68000Profile.All[0], ipl, new byte[X68000Profile.CgRomBytes]);
        machine.Bus.Storage.InsertDisk(0, disk);
        machine.Machine.Run(20_000, CancellationToken.None);
        X68000MachineSnapshot state = machine.Capture();
        machine.Machine.Run(100_000, CancellationToken.None);
        Assert.Equal(0xBEEF, machine.Bus.ReadWordBigEndian(0x30000, default));
        Assert.Equal(3, machine.Bus.InterruptLevel);
        Assert.Equal(15, machine.Bus.AcknowledgeInterrupt(3));
        Assert.Equal(1, machine.Bus.InterruptLevel);
        Assert.Equal(0x60, machine.Bus.AcknowledgeInterrupt(1));
        machine.Restore(state);
        machine.Machine.Run(100_000, CancellationToken.None);
        Assert.Equal(0xBEEF, machine.Bus.ReadWordBigEndian(0x30000, default));
    }

    private sealed class TestDisk : IDiskImage
    {
        public byte[] Data { get; } = new byte[512];
        public int Tracks => 1;
        public int Sides => 1;
        public int SectorsPerTrack => 1;
        public int SectorSize => 512;
        public bool IsWritable => true;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => Data;
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(Data);
    }
}
