using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class Bbc1770Tests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AcornLatchSelectsDensityAndTransfersSector(bool doubleDensity)
    {
        BbcMicroBus bus = new();
        TestDisk disk = new();
        bus.InsertDisk(1, disk);
        bus.Write(0xFE80, (byte)(0x20 | 0x02 | (doubleDensity ? 0 : 0x08)));
        Assert.Equal(1, bus.Fdc.SelectedDrive);
        Assert.Equal(doubleDensity, bus.Fdc.CaptureState().DoubleDensity);
        bus.Write(0xFE86, 0);
        bus.Write(0xFE84, 0x80);
        List<byte> result = [];
        for (int i = 0; i < 20000 && result.Count < 256; i++)
        {
            bus.Advance(16);
            if (bus.Fdc.Drq) result.Add(bus.Read(0xFE87));
        }
        Assert.Equal(disk.Data, result);
        bus.Advance(1000);
        Assert.True(bus.Fdc.InterruptRequest);
        _ = bus.Read(0xFE84);
        Assert.False(bus.Fdc.InterruptRequest);
        bus.Write(0xFE84, 0xA0);
        int written = 0;
        for (int i = 0; i < 20000 && written < 256; i++)
        {
            bus.Advance(16);
            if (bus.Fdc.Drq) bus.Write(0xFE87, (byte)(written++ ^ 0x5A));
        }
        bus.Advance(1000);
        Assert.Equal(256, written);
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0x5A)), disk.Data);
        bus.Write(0xFE84, 0xD8);
        Assert.True(bus.Fdc.InterruptRequest);
        bus.Write(0xFE80, 0);
        Assert.False(bus.Fdc.InterruptRequest);
        Assert.False(bus.Fdc.IsBusy);
    }

    private sealed class TestDisk : IDiskImage
    {
        public byte[] Data { get; } = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        public int Tracks => 40;
        public int Sides => 1;
        public int SectorsPerTrack => 10;
        public int SectorSize => 256;
        public int FirstSector => 0;
        public bool IsWritable => true;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int number) => Data;
        public void WriteSector(int track, int side, int number, ReadOnlySpan<byte> data) => data.CopyTo(Data);
    }
}
