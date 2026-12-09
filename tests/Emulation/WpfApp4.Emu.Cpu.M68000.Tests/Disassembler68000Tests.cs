using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Disassembler68000Tests
{
    [Theory]
    [InlineData("4E71", 0x1000, "NOP", 2)]
    [InlineData("7001", 0x1000, "MOVEQ #$01,D0", 2)]
    [InlineData("6002", 0x1000, "BRA.S $001004", 2)]
    [InlineData("60000002", 0x1000, "BRA.W $001006", 4)]
    [InlineData("203C12345678", 0x1000, "MOVE.L #$12345678,D0", 6)]
    [InlineData("4E75", 0x1000, "RTS", 2)]
    [InlineData("A123", 0x1000, "LINE-A #$123", 2)]
    public void Decode_FormatsInstructionAndReturnsLength(string hex, uint pc, string expected, int expectedLength)
    {
        var bytes = Convert.FromHexString(hex);
        var result = Disassembler68000.Decode(pc, address => address - pc < bytes.Length ? bytes[address - pc] : (byte)0);

        Assert.Equal(expected, result.Text);
        Assert.Equal(expectedLength, result.Length);
    }

    [Fact]
    public void Listing_ShowsCurrentPcAndBreakpoints()
    {
        byte[] code = [0x4E, 0x71, 0x4E, 0x75];

        var listing = Disassembler68000.Disassemble(0x2000, 2,
            address => code[address - 0x2000], 0x2002, new HashSet<uint> { 0x2000 });

        Assert.Contains("● $002000  4E 71", listing);
        Assert.Contains("> $002002  4E 75", listing);
    }

    [Fact]
    public void ListingWrapsAtTheMachineAddressLimit()
    {
        string listing = Disassembler68000.Disassemble(0x0F_FFFE, 2,
            address => (address & 1) == 0 ? (byte)0x4E : (byte)0x71,
            0x10_0000, addressMask: 0x0F_FFFF);

        Assert.Contains("  $0FFFFE  4E 71", listing, StringComparison.Ordinal);
        Assert.Contains("> $000000  4E 71", listing, StringComparison.Ordinal);
    }
}
