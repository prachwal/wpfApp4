using WpfApp4.Emu.Devices.Fdc;
using Xunit;

namespace WpfApp4.Emu.Devices.Nec.Tests;

public sealed class Fdc765PioTransferTests
{
    private sealed class TestDisk : IDiskImage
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

    [Fact]
    public void ReadAndWriteRawSectorAcrossSnapshot()
    {
        TestDisk disk = new();
        Fdc765 fdc = new(1);
        fdc.Insert(0, disk);
        fdc.SetMotor(true);
        foreach (byte value in new byte[] { 0x45, 0, 0, 0, 1, 1, 1, 0x1B, 0xFF }) fdc.WriteData(value);
        fdc.Advance(22 * Fdc765.CyclesPerByte);
        fdc.WriteData(0x41);
        Fdc765State state = fdc.CaptureState();
        Fdc765 restored = new(1);
        restored.Insert(0, disk);
        restored.RestoreState(state);
        for (int i = 1; i < 256; i++)
        {
            restored.Advance(Fdc765.CyclesPerByte);
            restored.WriteData(0x42);
        }
        Assert.True(restored.InterruptRequest);
        Assert.Equal(0x41, disk.ReadSector(0, 0, 1).Span[0]);
        Assert.Equal(0x42, disk.ReadSector(0, 0, 1).Span[1]);
        for (int i = 0; i < 7; i++) _ = restored.ReadData();
        foreach (byte value in new byte[] { 0x46, 0, 0, 0, 1, 1, 1, 0x1B, 0xFF }) restored.WriteData(value);
        restored.Advance(38 * Fdc765.CyclesPerByte);
        Assert.Equal(0x41, restored.ReadData());
    }
}
