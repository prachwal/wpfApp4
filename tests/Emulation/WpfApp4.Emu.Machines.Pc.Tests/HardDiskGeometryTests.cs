using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class HardDiskGeometryTests
{
    private static byte[] Mbr(int cylinders, int heads, int sectors, uint start)
    {
        byte[] mbr = new byte[512];
        var entry = mbr.AsSpan(0x1BE, 16);
        entry[0] = 0x80;
        entry[4] = 0x06;
        uint count = (uint)(cylinders * heads * sectors) - start;
        WriteChs(entry[1..4], start, heads, sectors);
        WriteChs(entry[5..8], start + count - 1, heads, sectors);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], start);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], count);
        mbr[510] = 0x55; mbr[511] = 0xAA;
        return mbr;
    }

    private static void WriteChs(Span<byte> target, uint lba, int heads, int sectors)
    {
        uint cylinder = lba / (uint)(heads * sectors);
        target[0] = (byte)(lba / sectors % heads);
        target[1] = (byte)((lba % sectors + 1) | ((cylinder >> 2) & 0xC0));
        target[2] = (byte)cylinder;
    }

    [Fact]
    public void MbrChs_SelectsConsistentGeometryWhenFileSizeIsAmbiguous()
    {
        const long length = 252L * 4 * 17 * 512;
        byte[] mbr = Mbr(252, 4, 17, 17);
        Assert.NotEqual((252, 4, 17), RawHardDiskImage.DetectGeometry(length));
        var geometry = RawHardDiskImage.DetectGeometry(length, mbr);
        Assert.Equal((252, 4, 17), geometry);
        Assert.Equal(DiskGeometryWarning.None, RawHardDiskImage.ValidateGeometry(length, mbr, geometry));
    }

    [Fact]
    public void InvalidPartitionAndIncompleteCylinder_AreReported()
    {
        const long length = 306L * 4 * 17 * 512;
        byte[] mbr = Mbr(306, 4, 17, 17);
        var geometry = (306, 4, 17);
        mbr[0x1BE + 6] = 0x01;
        Assert.Equal(DiskGeometryWarning.PartitionTable, RawHardDiskImage.ValidateGeometry(length, mbr, geometry));
        Assert.Equal(DiskGeometryWarning.ImageSize | DiskGeometryWarning.PartitionTable,
            RawHardDiskImage.ValidateGeometry(length + 512, mbr, geometry));
        BinaryPrimitives.WriteUInt32LittleEndian(mbr.AsSpan(0x1BE + 12), uint.MaxValue);
        Assert.True(RawHardDiskImage.ValidateGeometry(length, mbr, geometry).HasFlag(DiskGeometryWarning.PartitionTable));
    }

    [Fact]
    public void BlankDisk_HasNoPartitionWarning()
    {
        const long length = 306L * 4 * 17 * 512;
        Assert.Equal(DiskGeometryWarning.None, RawHardDiskImage.ValidateGeometry(length, new byte[512], (306, 4, 17)));
    }
}
