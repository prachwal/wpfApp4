using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcDisassemblerX87Tests
{
    [Fact]
    public void MemoryFormsDecodeAllEscapesAndConsumeDisplacements()
    {
        byte[] program = [0xD8, 0x00, 0xD9, 0x46, 0xFE, 0xDA, 0x06, 0x34, 0x12,
            0xDB, 0x2E, 0x34, 0x12, 0xDC, 0x07, 0xDD, 0x3E, 0x34, 0x12,
            0xDE, 0x00, 0xDF, 0x2E, 0x34, 0x12, 0xF4];

        string listing = Pc8086Disassembler.Disassemble(0, 9, address => program[address], is80286: true);
        string listing386 = Pc386Disassembler.Disassemble(0, 9, address => program[address]);

        foreach (string text in new[] { "FADD DWORD PTR [BX+SI]", "FLD DWORD PTR [BP-$2]", "FIADD DWORD PTR [$1234]",
            "FLD TBYTE PTR [$1234]", "FADD QWORD PTR [BX]", "FNSTSW WORD PTR [$1234]",
            "FIADD WORD PTR [BX+SI]", "FILD QWORD PTR [$1234]", "HLT" })
        {
            Assert.Contains(text, listing, StringComparison.Ordinal);
            Assert.Contains(text, listing386, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RegisterFormsAnd387OnlyInstructionsAreDistinguished()
    {
        byte[] program = [0xD8, 0xC1, 0xD9, 0xC2, 0xDC, 0xE1, 0xDE, 0xD9, 0xDB, 0xE3,
            0xDF, 0xE0, 0xD9, 0xFE, 0xDD, 0xE9, 0xDA, 0xE9];

        string listing = Pc386Disassembler.Disassemble(0, 9, address => program[address]);
        string listing286 = Pc8086Disassembler.Disassemble(0, 9, address => program[address], is80286: true);

        foreach (string text in new[] { "FADD ST(0),ST(1)", "FLD ST(2)", "FSUBR ST(1),ST(0)", "FCOMPP", "FNINIT", "FNSTSW AX" })
        {
            Assert.Contains(text, listing, StringComparison.Ordinal);
            Assert.Contains(text, listing286, StringComparison.Ordinal);
        }
        Assert.Contains("FSIN", listing, StringComparison.Ordinal);
        Assert.Contains("FUCOMP ST(1)", listing, StringComparison.Ordinal);
        Assert.Contains("FUCOMPP", listing, StringComparison.Ordinal);
        Assert.Contains("DB $D9,$FE", listing286, StringComparison.Ordinal);
        Assert.Contains("DB $DD,$E9", listing286, StringComparison.Ordinal);
    }

    [Fact]
    public void RepeatedOverridesAndShortBranchesUseCorrectInstructionLength()
    {
        byte[] program = [0x70, 0xFE, 0xEB, 0x01, 0x66, 0x66, 0xB8, 0x78, 0x56, 0x34, 0x12,
            0x67, 0x67, 0xD9, 0x44, 0x8D, 0xF0, 0xF4];

        string listing = Pc386Disassembler.Disassemble(0, 5, address => program[address]);

        Assert.Contains("JO $00000000", listing, StringComparison.Ordinal);
        Assert.Contains("JMP $00000005", listing, StringComparison.Ordinal);
        Assert.Contains("MOV EAX,#$12345678", listing, StringComparison.Ordinal);
        Assert.Contains("FLD DWORD PTR [EBP+ECX*4-$10]", listing, StringComparison.Ordinal);
        Assert.Contains("$00000011:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }
}
