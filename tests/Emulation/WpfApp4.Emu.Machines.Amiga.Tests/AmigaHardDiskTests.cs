using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaHardDiskTests
{
    [Fact]
    public void HdfReadWriteAndDirtyTrackingWorkAcrossSectors()
    {
        byte[] image = new byte[AmigaHardDisk.SectorBytes * 64]; // 32 KiB (2 cylinders x 1 head x 32 sectors)
        for (int i = 0; i < 512; i++) image[512 * 3 + i] = (byte)(i & 0xFF);

        AmigaHardDisk hdd = new();
        hdd.AttachImage(image);
        Assert.True(hdd.HasImage);
        Assert.Equal(64u, hdd.TotalSectors);
        Assert.Equal(2u, hdd.Cylinders);
        Assert.False(hdd.IsDirty);

        // Read sector 3 via command + data port.
        hdd.SetLba(3);
        hdd.ExecuteCommand(AmigaHardDisk.CommandReadSector);
        for (int i = 0; i < 512; i++)
            Assert.Equal((byte)(i & 0xFF), hdd.ReadDataByte());

        // Write sector 7 via command + data port.
        hdd.SetLba(7);
        hdd.ExecuteCommand(AmigaHardDisk.CommandWriteSector);
        for (int i = 0; i < 512; i++)
            hdd.WriteDataByte((byte)(0xAA ^ (i & 0xFF)));

        Assert.True(hdd.IsDirty);
        byte[] readback = new byte[512];
        Assert.True(hdd.ReadSector(7, readback));
        Assert.Equal((byte)0xAA, readback[0]);
        Assert.Equal((byte)(0xAA ^ 0xFF), readback[255]);

        // Snapshot round-trip.
        hdd.SetLba(3);
        hdd.ExecuteCommand(AmigaHardDisk.CommandReadSector);
        Assert.Equal(0, hdd.ReadDataByte());
        AmigaHardDiskSnapshot snap = hdd.Capture();
        hdd.Reset();
        hdd.Restore(snap);
        Assert.Equal(1, hdd.ReadDataByte());
    }

    [Fact]
    public void WriteProtectedOrInvalidHdfCommandsReportError()
    {
        AmigaHardDisk hdd = new();
        Assert.Throws<ArgumentException>(() => hdd.AttachImage(new byte[100]));

        hdd.AttachImage(new byte[AmigaHardDisk.SectorBytes * 4], writeProtected: true);
        hdd.SetLba(0);
        hdd.ExecuteCommand(AmigaHardDisk.CommandWriteSector);
        Assert.NotEqual(0, hdd.Error);
        Assert.False(hdd.IsDirty);

        hdd.SetLba(99);
        hdd.ExecuteCommand(AmigaHardDisk.CommandReadSector);
        Assert.NotEqual(0, hdd.Error);
    }
}
