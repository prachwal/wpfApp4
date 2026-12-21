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
        Assert.False(fdc.InterruptRequest);
        Assert.Equal(0x70, fdc.ReadStatus());
        Assert.Equal(0xff, fdc.ReadData());
        fdc.Advance(18 * Fdc765.CyclesPerByte);
        for (int i = 0; i < 128; i++)
        {
            Assert.True(fdc.InterruptRequest);
            Assert.Equal(0xF0, fdc.ReadStatus());
            Assert.Equal(0x5a, fdc.ReadData());
            if (i == 127) break;
            Assert.False(fdc.InterruptRequest);
            fdc.Advance(Fdc765.CyclesPerByte);
        }
        Assert.True(fdc.InterruptRequest);
        _ = fdc.ReadData();
        Assert.False(fdc.InterruptRequest);
    }

    [Fact]
    public void ByteTimingAndOverrunSurviveRestoreAndTerminalCount()
    {
        var fdc = new Fdc765(1);
        fdc.Insert(0, new OneSectorDisk());
        fdc.SetMotor(true);
        foreach (byte value in new byte[] { 0x46, 0, 0, 0, 1, 0, 1, 0, 128 }) fdc.WriteData(value);
        fdc.Advance(38 * Fdc765.CyclesPerByte - 1);
        var waiting = fdc.CaptureState();
        fdc.Advance(1);
        Assert.True(fdc.InterruptRequest);
        fdc.Advance(64);
        Assert.Equal(0x5a, fdc.ReadData());
        var between = fdc.CaptureState();
        fdc.Advance(63);
        Assert.False(fdc.InterruptRequest);
        fdc.Advance(1);
        Assert.True(fdc.InterruptRequest);
        fdc.RestoreState(between);
        fdc.Advance(64 + Fdc765.CyclesPerByte);
        Assert.Equal(0x10, ReadStatus1(fdc));
        fdc.RestoreState(waiting);
        fdc.TerminalCount();
        Assert.True(fdc.InterruptRequest);
        Assert.Equal(0, ReadStatus1(fdc));
        fdc.Reset();
        Assert.False(fdc.InterruptRequest);
    }

    private static byte ReadStatus1(Fdc765 fdc)
    {
        _ = fdc.ReadData();
        return fdc.ReadData();
    }

    [Fact]
    public void TerminalCountAfterLastByteAcknowledgesEndOfCylinder()
    {
        var fdc = new Fdc765(1);
        fdc.Insert(0, new OneSectorDisk());
        fdc.SetMotor(true);
        foreach (byte value in new byte[] { 0x46, 0, 0, 0, 1, 0, 1, 0, 128 }) fdc.WriteData(value);
        fdc.Advance(38 * Fdc765.CyclesPerByte);
        for (int i = 0; i < 128; i++)
        {
            Assert.Equal(0x5a, fdc.ReadData());
            if (i < 127) fdc.Advance(Fdc765.CyclesPerByte);
        }
        fdc.TerminalCount();
        Assert.Equal(0, fdc.ReadData());
        Assert.Equal(0, fdc.ReadData());
    }

    [Fact]
    public void TerminalCountPadsAnActiveWriteAndDoesNotWriteBeforeFirstByte()
    {
        var disk = new OneSectorDisk();
        var fdc = new Fdc765(1);
        fdc.Insert(0, disk);
        fdc.SetMotor(true);
        byte[] command = [0x45, 0, 0, 0, 1, 0, 1, 0, 128];
        foreach (var value in command) fdc.WriteData(value);
        fdc.TerminalCount();
        Assert.All(disk.ReadSector(0, 0, 1).ToArray(), value => Assert.Equal(0x5a, value));
        for (int i = 0; i < 7; i++) _ = fdc.ReadData();
        foreach (var value in command) fdc.WriteData(value);
        fdc.Advance(22 * Fdc765.CyclesPerByte);
        Assert.Equal(0xB0, fdc.ReadStatus());
        fdc.WriteData(0x42);
        fdc.TerminalCount();
        var data = disk.ReadSector(0, 0, 1).ToArray();
        Assert.Equal(0x42, data[0]);
        Assert.All(data.Skip(1), value => Assert.Equal(0, value));
    }

    [Fact]
    public void SeekInterruptSurvivesDataAcknowledgementAndLegacyStateRestores()
    {
        var fdc = new Fdc765(1);
        fdc.Insert(0, new OneSectorDisk());
        fdc.SetMotor(true);
        foreach (byte value in new byte[] { 0x46, 0, 0, 0, 1, 0, 1, 0, 128 }) fdc.WriteData(value);
        var waiting = fdc.CaptureState();
        fdc.SignalReadyChange(0, true);
        Assert.True(fdc.InterruptRequest);
        fdc.Advance(38 * Fdc765.CyclesPerByte);
        _ = fdc.ReadData();
        Assert.True(fdc.InterruptRequest);
        fdc.TerminalCount();
        for (int i = 0; i < 7; i++) _ = fdc.ReadData();
        Assert.True(fdc.InterruptRequest);
        fdc.WriteData(0x08);
        Assert.False(fdc.InterruptRequest);
        Assert.Equal(0xC0, fdc.ReadData());
        _ = fdc.ReadData();
        fdc.RestoreState(waiting with { Pio = waiting.Pio! with { ByteReady = null, ByteDelay = 0 } });
        Assert.True(fdc.InterruptRequest);
        Assert.Equal(0x5a, fdc.ReadData());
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
