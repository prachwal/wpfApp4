using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaProFileTests
{
    [Fact]
    public void BlankImagesHaveExpectedSizesAndBlockCounts()
    {
        LisaProFileImage img5 = LisaProFileImage.CreateBlank(tenMegabyte: false);
        Assert.Equal(LisaProFileImage.Blocks5Mb, img5.BlockCount);
        Assert.Equal(LisaProFileImage.Size5Mb, img5.ByteLength);
        Assert.False(img5.IsWidget);

        LisaProFileImage img10 = LisaProFileImage.CreateBlank(tenMegabyte: true, isWidget: true);
        Assert.Equal(LisaProFileImage.Blocks10Mb, img10.BlockCount);
        Assert.Equal(LisaProFileImage.Size10Mb, img10.ByteLength);
        Assert.True(img10.IsWidget);
    }

    [Fact]
    public void InvalidImageSizeIsRejected()
    {
        Assert.Throws<InvalidDataException>(() => LisaProFileImage.Load(new byte[1024]));
    }

    [Fact]
    public void DiskCopy42ProFileImageLoadsAndRoundTrips()
    {
        byte[] dc42 = new byte[LisaProFileImage.Dc42Size5Mb];
        dc42[0x52] = 0x01;
        dc42[0x53] = 0x00;
        int block = 7;
        int dataOffset = LisaProFileImage.Dc42HeaderSize + (block * LisaProFileImage.SectorSize);
        int tagOffset = LisaProFileImage.Dc42HeaderSize + (LisaProFileImage.Blocks5Mb * LisaProFileImage.SectorSize) + (block * LisaProFileImage.TagSize);
        dc42[tagOffset] = 0xAA;
        dc42[dataOffset] = 0x3C;

        LisaProFileImage loaded = LisaProFileImage.Load(dc42);
        Assert.Equal(LisaProFileImage.Blocks5Mb, loaded.BlockCount);

        byte[] readBack = new byte[LisaProFileImage.BlockSize];
        Assert.True(loaded.TryReadBlock(block, readBack));
        Assert.Equal(0xAA, readBack[0]);
        Assert.Equal(0x3C, readBack[LisaProFileImage.TagSize]);

        byte[] saved = loaded.ToFileBytes();
        Assert.Equal(dc42.Length, saved.Length);
        Assert.Equal(0xAA, saved[tagOffset]);
        Assert.Equal(0x3C, saved[dataOffset]);
    }

    [Fact]
    public void UnattachedDriveIdlesParallelPortHigh()
    {
        Via6522 via = new();
        LisaProFileDrive drive = new(via);
        Assert.False(drive.DriveAttached);
        Assert.Equal(0xFF, via.PortBInput);
        Assert.NotEqual(0, via.PortBInput & LisaProFileDrive.MaskOcd);
    }

    [Fact]
    public void AttachedDriveCompletesReadAndWriteProtocolAndSnapshots()
    {
        Via6522 via = new();
        LisaProFileDrive drive = new(via, hasWidget: false);
        LisaProFileImage image = LisaProFileImage.CreateBlank();
        Assert.True(drive.Insert(image));
        Assert.Equal(0, via.PortBInput & LisaProFileDrive.MaskOcd);

        // Prepare block 5 with known tag + data
        byte[] block = new byte[LisaProFileImage.BlockSize];
        block[0] = 0xAA;
        block[LisaProFileImage.TagSize] = 0x5A;
        Assert.True(image.TryWriteBlock(5, block));
        image.ClearDirty();

        // Host idles /CMD high, then asserts /CMD (PB4 = 0)
        via.Write(0, LisaProFileDrive.MaskCmd);
        via.Write(2, LisaProFileDrive.MaskCmd);
        via.Write(0, 0x00);
        Assert.Equal(0x01, via.PortAInput);

        // Host acknowledges with 0x55 and sends 6-byte Read command for block 5
        via.Write(3, 0xFF);
        via.Write(15, 0x55);
        via.Write(15, LisaProFileDrive.CmdRead);
        via.Write(15, 0x00);
        via.Write(15, 0x00);
        via.Write(15, 0x05);
        via.Write(15, 0x01);
        via.Write(15, 0x00);
        Assert.Equal(0x02, via.PortAInput);

        // Host confirms read and switches Port A to input
        via.Write(15, 0x55);
        via.Write(3, 0x00);
        via.Write(12, 0x0E); // CA2 manual idle high before reading bytes

        byte[] received = new byte[4 + LisaProFileImage.BlockSize];
        for (int i = 0; i < received.Length; i++)
        {
            received[i] = via.Read(15);
            via.Write(12, 0x0C); // CA2 low
            via.Write(12, 0x0E); // CA2 high
        }

        Assert.Equal(0x00, received[0]);
        Assert.Equal(0xAA, received[4]);
        Assert.Equal(0x5A, received[4 + LisaProFileImage.TagSize]);
        Assert.Equal(1, drive.BlocksRead);

        // Snapshot & restore preserves counters
        LisaProFileDriveState state = drive.Capture();
        drive.Reset();
        drive.Restore(state);
        Assert.Equal(1, drive.BlocksRead);
    }
}
