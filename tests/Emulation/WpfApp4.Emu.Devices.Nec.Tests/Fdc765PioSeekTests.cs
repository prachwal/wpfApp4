using WpfApp4.Emu.Devices.Fdc;
using Xunit;

namespace WpfApp4.Emu.Devices.Nec.Tests;

public sealed class Fdc765PioSeekTests
{
    [Fact]
    public void NonDmaDataTransferRequestsInterruptUntilResultIsRead()
    {
        var fdc = new Fdc765(1);
        fdc.Insert(0, new OneSectorDisk());
        fdc.SetMotor(true);
        foreach (byte value in new byte[] { 0x06, 0, 0, 0, 1, 0, 1, 0, 128 }) fdc.WriteData(value);
        Assert.True(fdc.InterruptRequest);
        for (int i = 0; i < 128; i++) Assert.Equal(0x5a, fdc.ReadData());
        Assert.True(fdc.InterruptRequest);
        _ = fdc.ReadData();
        Assert.False(fdc.InterruptRequest);
    }

    private sealed class OneSectorDisk : IDiskImage
    {
        private readonly byte[] _sector = Enumerable.Repeat((byte)0x5a, 128).ToArray();
        public int Tracks => 1;
        public int Sides => 1;
        public int SectorsPerTrack => 1;
        public int SectorSize => 128;
        public bool IsWritable => true;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _sector;
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(_sector);
    }

    [Theory]
    [InlineData(0x07, 0)]
    [InlineData(0x0f, 4)]
    public void SeekInterruptArrivesAfterCommandAndSurvivesRestore(int command, int target)
    {
        var fdc = new Fdc765(1);
        fdc.WriteData((byte)command);
        fdc.WriteData(0);
        if (command == 0x0f) fdc.WriteData((byte)target);
        Assert.False(fdc.InterruptRequest);
        Assert.Equal(0x81, fdc.ReadStatus());
        fdc.Advance(10_000);
        var state = fdc.CaptureState();
        fdc.Advance(100_000);
        Assert.True(fdc.InterruptRequest);
        fdc.RestoreState(state);
        Assert.False(fdc.InterruptRequest);
        fdc.Advance(100_000);
        Assert.True(fdc.InterruptRequest);
        fdc.WriteData(0x08);
        Assert.False(fdc.InterruptRequest);
        Assert.Equal(0x20, fdc.ReadData());
        Assert.Equal(target, fdc.ReadData());

        fdc.WriteData(0x07);
        fdc.WriteData(0);
        fdc.Reset();
        fdc.Advance(100_000);
        Assert.False(fdc.InterruptRequest);
    }
}
