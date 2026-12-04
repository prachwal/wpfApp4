using WpfApp4.Emu.Media.Pc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>CD image reading: plain 2048-byte ISO, raw 2352-byte MODE 1 and MODE 2 form 1 tracks (ECMA-130), read only.</summary>
public sealed class IsoImageTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("isoimage").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Raw(int sectors, byte mode)
    {
        var bytes = new byte[sectors * 2352];
        for (var s = 0; s < sectors; s++)
        {
            var at = s * 2352;
            for (var i = 1; i <= 10; i++) bytes[at + i] = 0xFF;
            bytes[at + 15] = mode;
            var data = at + (mode == 1 ? 16 : 24);
            for (var i = 0; i < 2048; i++) bytes[data + i] = (byte)(s + i);
        }
        return bytes;
    }

    [Fact]
    public void PlainIso_ShouldReadBlocksAndZeroPastTheEnd()
    {
        var bytes = new byte[3 * 2048];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(i / 2048 + 10);
        using var image = IsoImage.Open(Write("a.iso", bytes));

        Assert.Equal(3, image.TotalSectors);
        Assert.False(image.IsRaw);
        var block = new byte[2048];
        image.ReadSector(2, block);
        Assert.All(block, b => Assert.Equal(12, b));
        image.ReadSector(3, block);
        Assert.All(block, b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    public void RawBin_ShouldSkipTheSyncHeaderAndSubHeader(byte mode)
    {
        using var image = IsoImage.Open(Write("a.bin", Raw(4, mode)));

        Assert.True(image.IsRaw);
        Assert.Equal(4, image.TotalSectors);
        var block = new byte[2048];
        image.ReadSector(3, block);
        Assert.Equal(3, block[0]);
        Assert.Equal(unchecked((byte)(3 + 2047)), block[2047]);
    }

    [Fact]
    public void RawBin_InAudioOrUnknownMode_ShouldBeRefused()
    {
        var path = Write("bad.bin", Raw(2, 0));
        Assert.Throws<InvalidDataException>(() => IsoImage.Open(path));
    }

    [Fact]
    public void ShorterThanOneSector_ShouldBeRefused()
    {
        var path = Write("tiny.iso", new byte[100]);
        Assert.Throws<InvalidDataException>(() => IsoImage.Open(path));
    }

    [Fact]
    public void Open_ShouldNeverWriteAndAllowOtherReaders()
    {
        var path = Write("a.iso", new byte[2048]);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            using var first = IsoImage.Open(path); // a read-only file opens
            using var second = IsoImage.Open(path); // and so does a second reader (the same disc in two machines)
            Assert.Equal(1, second.TotalSectors);
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }
}
