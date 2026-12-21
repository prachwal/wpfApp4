using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxImdImageTests
{
    private static byte[] Image()
    {
        List<byte> bytes = [.. "IMD test"u8, 0x1a,
            2, 0, 0, 2, 0, 2, 1, 2, 0x22, 2, 0x11,
            5, 1, 0, 1, 1, 1, 1];
        bytes.AddRange(Enumerable.Range(0, 256).Select(i => (byte)i));
        return [.. bytes];
    }

    [Fact]
    public void MixedSectorSizesAndOrderSurviveWriteAndRoundTrip()
    {
        MtxImdImage image = new(Image(), true);
        Assert.Equal(2, image.Tracks);
        Assert.Equal(128, image.GetSectorSize(0, 0, 1));
        Assert.Equal(256, image.GetSectorSize(1, 0, 1));
        Assert.Equal(0x11, image.ReadSector(0, 0, 1).Span[0]);
        byte[] data = Enumerable.Range(0, 128).Select(i => (byte)i).ToArray();
        image.WriteSector(0, 0, 2, data);
        MtxImdImage restored = new(image.ToArray(), false);
        Assert.Equal(data, restored.ReadSector(0, 0, 2).ToArray());
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)i), restored.ReadSector(1, 0, 1).ToArray());
        Assert.Throws<InvalidOperationException>(() => restored.WriteSector(0, 0, 1, data));
    }

    [Fact]
    public void FdxDmaReads128ByteSectorFromImageDisk()
    {
        var image = new MtxImdImage(Image(), true);
        MtxBus bus = new();
        bus.SetFdxAttached(true);
        bus.InsertDisk(0, image);
        bus.Out(0x44, 0x24);
        bus.Out(0x46, 0);
        bus.Out(0x47, 0xc0);
        bus.Out(0x42, 1);
        bus.Out(0x40, 0x80);
        bus.Advance(100_000);
        Assert.Equal(Enumerable.Repeat((byte)0x11, 128), Enumerable.Range(0xc000, 128).Select(a => bus.Read((ushort)a)));
        Assert.Equal(0xc080, bus.Fdx!.Capture().DmaAddress);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(255)]
    public void FdxReportsRecordNotFoundForInvalidImdSector(byte sector)
    {
        MtxBus bus = new();
        bus.SetFdxAttached(true);
        bus.InsertDisk(0, new MtxImdImage(Image(), false));
        bus.Out(0x44, 0x24);
        bus.Out(0x42, sector);
        bus.Out(0x40, 0x80);
        bus.Advance(100_000);
        Assert.Equal(0x10, bus.In(0x40) & 0x10);
    }

    [Fact]
    public void RejectsTruncatedAndDamagedImages()
    {
        byte[] data = Image();
        Assert.Throws<InvalidDataException>(() => new MtxImdImage(data[..^1], true));
        data[16] = 5;
        Assert.Throws<InvalidDataException>(() => new MtxImdImage(data, true));
    }
}
