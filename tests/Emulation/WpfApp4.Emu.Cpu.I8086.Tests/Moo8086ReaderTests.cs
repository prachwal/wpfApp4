using System.IO.Compression;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Moo8086ReaderTests
{
    [Fact]
    public void Read_ParsesSyntheticWordBusTrace()
    {
        var bytes = Convert.FromHexString(
            "4D4F4F200C000000010200000100000038303836544553548D00000000000000" +
            "4E414D4507000000030000006E6F7042595453050000000100000090494E4954" +
            "2A00000052454753040000000100341252414D2009000000010000004523010090" +
            "5155455505000000010000009046494E4118000000524547530400000001003412" +
            "524D534B040000000100FFFF4359434C1300000001000000004423010000000000" +
            "909004010100");
        using var compressed = Compress(bytes);
        var vector = Assert.Single(Moo8086Reader.Read(compressed));
        Assert.Equal("nop", vector.Name);
        Assert.Equal((ushort)0x1234, vector.Initial.Registers["ax"]);
        Assert.Equal((byte)0x90, vector.Initial.Ram[0x12345]);
        Assert.True(vector.Initial.HasQueue);
        Assert.False(vector.Final.HasQueue);
        Assert.Equal((ushort)0xFFFF, vector.Final.Masks["ax"]);
        var start = Assert.Single(vector.BusStarts);
        Assert.Equal("CODE", start.Status);
        Assert.Equal(0x12344u, start.Address);
        Assert.Equal(1, vector.Cycles);
    }

    [Fact]
    public void Read_RejectsTruncatedChunk()
    {
        using var compressed = Compress(Convert.FromHexString("4D4F4F200C00000001020000"));
        Assert.Throws<InvalidDataException>(() => Moo8086Reader.Read(compressed));
    }

    [Fact]
    public void Read_RejectsEightBitBusAndOtherVersions()
    {
        using var eightBit = Compress(Convert.FromHexString("4D4F4F200C000000010200000000000038303838"));
        using var otherVersion = Compress(Convert.FromHexString("4D4F4F200C000000010100000000000038303836"));
        Assert.Throws<InvalidDataException>(() => Moo8086Reader.Read(eightBit));
        Assert.Throws<InvalidDataException>(() => Moo8086Reader.Read(otherVersion));
    }

    [Fact]
    public void ReadRevocations_UsesCaseInsensitiveHashesAndRejectsInvalidEntries()
    {
        const string hash = "0123456789abcdef0123456789abcdef01234567";
        var revoked = Moo8086Reader.ReadRevocations(["# comment", "", hash]);
        Assert.Contains(hash.ToUpperInvariant(), revoked);
        Assert.Throws<InvalidDataException>(() => Moo8086Reader.ReadRevocations(["not-a-hash"]));
    }

    private static MemoryStream Compress(byte[] bytes)
    {
        var result = new MemoryStream();
        using (var gzip = new GZipStream(result, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(bytes);
        result.Position = 0;
        return result;
    }
}
