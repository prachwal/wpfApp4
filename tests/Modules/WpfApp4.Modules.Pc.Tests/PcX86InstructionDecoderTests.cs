using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcX86InstructionDecoderTests
{
    [Fact]
    public void Decode386LoadallUsesTwoBytesAndKeepsFollowingInstruction()
    {
        byte[] code = [0x0F, 0x07, 0xF4];
        string listing = Pc386Disassembler.Disassemble(0, 2, address => code[address]);
        Assert.Contains("LOADALL", listing, StringComparison.Ordinal);
        Assert.Contains("$00000002:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0xFFFEu, "JE $FFFE")]
    [InlineData(true, 0x1234FFFEu, "JE $1234FFFE")]
    public void RelativeBranchesUseLogicalIpAndOperandSize(bool bit32, uint ip, string expected)
    {
        byte[] code = [0x74, 0xFE, 0xF4];
        string listing = Pc386Disassembler.Disassemble(0xABCDE, 2, address => code[address - 0xABCDE],
            default32: bit32, logicalIp: ip);
        Assert.Contains(expected, listing, StringComparison.Ordinal);
        Assert.Contains("$000ABCE0:", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void RelativeBranchOn286WrapsLogicalIpAt16Bits()
    {
        byte[] code = [0xEB, 0x02];
        string listing = Pc8086Disassembler.Disassemble(0xFE000, 1, address => code[address - 0xFE000],
            is80286: true, logicalIp: 0xFFFC);
        Assert.Contains("JMP $0000", listing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0F31")]
    [InlineData("0FC8")]
    [InlineData("0FA2")]
    public void RejectsInstructionsIntroducedAfter386(string hex)
    {
        byte[] code = Convert.FromHexString(hex);
        string listing = Pc386Disassembler.Disassemble(0, 1, address => code[address]);
        Assert.Contains("DB $0F", listing, StringComparison.Ordinal);
    }
}
