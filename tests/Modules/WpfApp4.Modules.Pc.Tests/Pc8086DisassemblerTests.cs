using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class Pc8086DisassemblerTests
{
    [Theory]
    [InlineData(0x60, "JO")]
    [InlineData(0x64, "JE")]
    [InlineData(0x6F, "JG")]
    [InlineData(0x70, "JO")]
    [InlineData(0x7F, "JG")]
    public void ShortBranchesUseEndOfInstructionAndWrap(byte opcode, string mnemonic)
    {
        byte[] program = [0x26, opcode, 0xFC, 0xF4];
        string listing = Pc8086Disassembler.Disassemble(0xFFFE, 2,
            address => program[unchecked((ushort)(address - 0xFFFE))], is80286: false);

        Assert.Contains($"ES: {mnemonic} $FFFD", listing, StringComparison.Ordinal);
        Assert.Contains("$10001:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0xC0, "RET", 3)]
    [InlineData(0xC1, "RET", 1)]
    [InlineData(0xC8, "RETF", 3)]
    [InlineData(0xC9, "RETF", 1)]
    public void Undocumented8086ReturnAliasesConsumeTheirOperands(byte opcode, string mnemonic, int length)
    {
        byte[] program = [opcode, 0x34, 0x12, 0xF4];
        if (length == 1) program[1] = 0xF4;
        string listing = Pc8086Disassembler.Disassemble(0, 2, address => program[address]);

        Assert.Contains(mnemonic, listing, StringComparison.Ordinal);
        if (length == 3) Assert.Contains("#$1234", listing, StringComparison.Ordinal);
        Assert.Contains($"${length:X4}:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void PopCsAndLockAliasAreSpecificTo8086()
    {
        byte[] program = [0x0F, 0xF1, 0x90];
        string listing = Pc8086Disassembler.Disassemble(0, 2, address => program[address]);

        Assert.Contains("POP CS", listing, StringComparison.Ordinal);
        Assert.Contains("LOCK NOP", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void EnterKeepsPrefixAndConsumesBothImmediatesOn286()
    {
        byte[] program = [0xF3, 0xC8, 0x34, 0x12, 0x02, 0xF4];
        string listing = Pc8086Disassembler.Disassemble(0, 2, address => program[address], is80286: true);

        Assert.Contains("REP ENTER #$1234,#$02", listing, StringComparison.Ordinal);
        Assert.Contains("$0005:", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void NearAndFarTransfersUseEncodedOffsetsAndInstructionLengths()
    {
        byte[] program = [0xE8, 0xFD, 0xFF, 0xE9, 0x01, 0x00, 0xEA, 0x34, 0x12, 0x78, 0x56, 0xF4];
        string listing = Pc8086Disassembler.Disassemble(0, 4, address => program[address]);

        Assert.Contains("CALL $0000", listing, StringComparison.Ordinal);
        Assert.Contains("JMP $0007", listing, StringComparison.Ordinal);
        Assert.Contains("JMP FAR $5678:1234", listing, StringComparison.Ordinal);
        Assert.Contains("$000B:", listing, StringComparison.Ordinal);
    }
}
