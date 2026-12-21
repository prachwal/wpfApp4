using WpfApp4.Emu.Devices.Fdc;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordFd5MediaTests
{
    [Theory]
    [InlineData(163840, 0)]
    [InlineData(327680, 0)]
    [InlineData(327680, 1)]
    public void ReadAndWriteResumeOnTheSelectedHead(int size, int head)
    {
        byte[] raw = new byte[size];
        int offset = head * 4096;
        for (int i = 0; i < 256; i++) raw[offset + i] = (byte)(i ^ 0xa5);
        SordFd5DiskImage disk = new(raw, true);
        Fdc765 fdc = new(1);
        fdc.Insert(0, disk);
        fdc.SetMotor(true);
        Command(fdc, 0x46, head << 2, 0, head, 1, 1, 1, 0x1b, 0xff);
        fdc.Advance(38 * Fdc765.CyclesPerByte);
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(raw[offset + i], fdc.ReadData());
            fdc.Advance(Fdc765.CyclesPerByte);
        }
        var read = fdc.CaptureState();
        for (int i = 100; i < 256; i++)
        {
            Assert.Equal(raw[offset + i], fdc.ReadData());
            if (i < 255) fdc.Advance(Fdc765.CyclesPerByte);
        }
        fdc.RestoreState(read);
        for (int i = 100; i < 256; i++)
        {
            Assert.Equal(raw[offset + i], fdc.ReadData());
            if (i < 255) fdc.Advance(Fdc765.CyclesPerByte);
        }
        fdc.TerminalCount();
        Assert.Equal(head << 2, fdc.ReadData());
        Assert.Equal(0, fdc.ReadData());
        for (int i = 0; i < 5; i++) _ = fdc.ReadData();

        Command(fdc, 0x45, head << 2, 0, head, 2, 1, 2, 0x1b, 0xff);
        fdc.Advance(22 * Fdc765.CyclesPerByte);
        for (int i = 0; i < 100; i++)
        {
            fdc.WriteData((byte)i);
            fdc.Advance(Fdc765.CyclesPerByte);
        }
        var write = fdc.CaptureState();
        for (int i = 100; i < 256; i++)
        {
            fdc.WriteData((byte)i);
            if (i < 255) fdc.Advance(Fdc765.CyclesPerByte);
        }
        fdc.RestoreState(write);
        for (int i = 100; i < 256; i++)
        {
            fdc.WriteData((byte)i);
            if (i < 255) fdc.Advance(Fdc765.CyclesPerByte);
        }
        fdc.TerminalCount();
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)i), disk.ReadSector(0, head, 2).ToArray());
        Assert.Equal(raw.AsSpan(offset, 256).ToArray(), disk.ReadSector(0, head, 1).ToArray());
    }

    [Fact]
    public void WriteProtectionAndMissingSectorReturnErrorsWithoutChangingMedia()
    {
        byte[] raw = new byte[163840];
        SordFd5DiskImage disk = new(raw, false);
        Fdc765 fdc = new(1);
        fdc.Insert(0, disk);
        fdc.SetMotor(true);
        Command(fdc, 0x45, 0, 0, 0, 1, 1, 1, 0x1b, 0xff);
        Assert.Equal(0x40, fdc.ReadData());
        Assert.Equal(0x02, fdc.ReadData());
        for (int i = 0; i < 5; i++) _ = fdc.ReadData();
        Command(fdc, 0x46, 0, 0, 0, 17, 1, 17, 0x1b, 0xff);
        Assert.Equal(0x40, fdc.ReadData());
        Assert.Equal(0x04, fdc.ReadData());
        Assert.False(disk.Dirty);
        Assert.Equal(raw, disk.ToArray());
    }

    private static void Command(Fdc765 fdc, params int[] bytes)
    {
        foreach (int value in bytes) fdc.WriteData((byte)value);
    }
}
