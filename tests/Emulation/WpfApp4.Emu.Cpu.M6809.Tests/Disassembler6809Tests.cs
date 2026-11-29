using System.IO.Compression;

namespace WpfApp4.Emu.Cpu.M6809.Tests;

public sealed class Disassembler6809Tests
{
    [Fact]
    public void Length_MatchesEveryVector()
    {
        var checkedCount = 0;
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Vectors"), "*.moo.gz"))
        {
            using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            Assert.Equal("MOO ", M6809VectorTests.ReadFourCc(reader));
            reader.ReadBytes(reader.ReadInt32());
            while (M6809VectorTests.ReadVector(reader) is { } vector)
            {
                if (vector.Bytes.Length > 1 && M6809VectorTests.IsIndexedOpcode(vector.Bytes[0]) && !M6809VectorTests.IsValidIndexedPostbyte(vector.Bytes[1])) continue;
                if (vector.Bytes.Length > 1 && vector.Bytes[0] is 0x1E or 0x1F && !M6809VectorTests.IsValidTransferPostbyte(vector.Bytes[1])) continue;
                var (text, length) = Disassembler6809.Decode(0x1000, address => address - 0x1000 < vector.Bytes.Length ? vector.Bytes[address - 0x1000] : (byte)0);

                Assert.True(length == vector.Bytes.Length, $"{Path.GetFileName(path)} {Convert.ToHexString(vector.Bytes)}: {text} ma długość {length}");
                Assert.DoesNotContain("???", text);
                checkedCount++;
            }
        }

        Assert.True(checkedCount > 20_000, $"Sprawdzono tylko {checkedCount} wektorów.");
    }

    [Theory]
    [InlineData("867F", "LDA #$7F")]
    [InlineData("108E1234", "LDY #$1234")]
    [InlineData("CC0102", "LDD #$0102")]
    [InlineData("9610", "LDA <$10")]
    [InlineData("B7EFF8", "STA $EFF8")]
    [InlineData("A684", "LDA ,X")]
    [InlineData("A61F", "LDA -1,X")]
    [InlineData("A605", "LDA 5,X")]
    [InlineData("A69805", "LDA [$05,X]")]
    [InlineData("A688FB", "LDA -$05,X")]
    [InlineData("AEC1", "LDX ,U++")]
    [InlineData("A6E2", "LDA ,-S")]
    [InlineData("A6A5", "LDA B,Y")]
    [InlineData("A69F1234", "LDA [$1234]")]
    [InlineData("A68C02", "LDA $1005,PCR")]
    [InlineData("3416", "PSHS X,B,A")]
    [InlineData("3740", "PULU S")]
    [InlineData("3440", "PSHS U")]
    [InlineData("1F89", "TFR A,B")]
    [InlineData("1E01", "EXG D,X")]
    [InlineData("20FE", "BRA $1000")]
    [InlineData("8D02", "BSR $1004")]
    [InlineData("16FFFD", "LBRA $1000")]
    [InlineData("10260010", "LBNE $1014")]
    [InlineData("11A384", "CMPU ,X")]
    [InlineData("7EC000", "JMP $C000")]
    [InlineData("3F", "SWI")]
    [InlineData("113F", "SWI3")]
    [InlineData("4F", "CLRA")]
    [InlineData("01", "???")]
    public void Decode_WritesTheInstructionAsTheProgrammingManualDoes(string hex, string expected)
    {
        var bytes = Convert.FromHexString(hex);

        var (text, length) = Disassembler6809.Decode(0x1000, address => address - 0x1000 < bytes.Length ? bytes[address - 0x1000] : (byte)0);

        Assert.Equal(expected, text);
        Assert.Equal(bytes.Length, length);
    }

    [Fact]
    public void Listing_MarksTheCurrentInstructionAndBreakpoints()
    {
        byte[] code = [0x86, 0x01, 0x12, 0x39];

        var lines = Disassembler6809.Disassemble(0x2000, 3, address => code[address - 0x2000], 0x2002, new HashSet<ushort> { 0x2003 })
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();

        Assert.Equal("  $2000  86 01           LDA #$01", lines[0]);
        Assert.Equal("> $2002  12              NOP", lines[1]);
        Assert.Equal("● $2003  39              RTS", lines[2]);
    }
}
