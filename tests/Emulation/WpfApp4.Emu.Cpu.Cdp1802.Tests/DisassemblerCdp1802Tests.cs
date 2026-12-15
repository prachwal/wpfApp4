namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

public sealed class DisassemblerCdp1802Tests
{
    private static string Line(params byte[] code) =>
        DisassemblerCdp1802.Disassemble(address => address < code.Length ? code[address] : (byte)0, 0, 1);

    private static string FirstLine(params byte[] code) => Line(code);

    [Fact]
    public void Decodes_register_and_immediate_instructions_with_lengths()
    {
        Assert.Equal("$0000: F8 FF       LDI #$FF", FirstLine(0xF8, 0xFF));
        Assert.Equal("$0000: B1          PHI R1", FirstLine(0xB1));
        Assert.Equal("$0000: 02          LDN R2", FirstLine(0x02));
        Assert.Equal("$0000: 42          LDA R2", FirstLine(0x42));
        Assert.Equal("$0000: 51          STR R1", FirstLine(0x51));
        Assert.Equal("$0000: D4          SEP R4", FirstLine(0xD4));
        Assert.Equal("$0000: E0          SEX R0", FirstLine(0xE0));
        Assert.Equal("$0000: 7B          SEQ", FirstLine(0x7B));
        Assert.Equal("$0000: 68          UNDEF", FirstLine(0x68));
    }

    [Fact]
    public void Decodes_short_branch_with_page_local_target()
    {
        // BZ at $F023 with operand $23 branches back to $F023 (page containing the operand).
        byte[] code = new byte[0xF026];
        code[0xF023] = 0x32;
        code[0xF024] = 0x23;
        string line = DisassemblerCdp1802.Disassemble(address => code[address], 0xF023, 1);
        Assert.Equal("$F023: 32 23       BZ $F023", line);
    }

    [Theory]
    [InlineData(0x00FD, 0x0034)]
    [InlineData(0x00FE, 0x0034)]
    [InlineData(0x00FF, 0x0134)]
    [InlineData(0xFFFF, 0x0034)]
    public void Short_branch_uses_the_operand_page_at_boundaries(ushort address, int target)
    {
        string instruction = DisassemblerCdp1802.DisassembleInstruction(
            a => a == address ? (byte)0x30 : (byte)0x34, address, out int length);
        Assert.Equal($"BR ${target:X4}", instruction);
        Assert.Equal(2, length);
    }

    [Fact]
    public void Skip_has_no_encoded_operand()
    {
        string instruction = DisassemblerCdp1802.DisassembleInstruction(
            _ => (byte)0x38, 0, out int length);
        Assert.Equal("SKP", instruction);
        Assert.Equal(1, length);
    }

    [Fact]
    public void Decodes_long_branch_with_full_address()
    {
        Assert.Equal("$0000: C0 00 10    LBR $0010", FirstLine(0xC0, 0x00, 0x10));
        Assert.Equal("$0000: CA F0 00    LBNZ $F000", FirstLine(0xCA, 0xF0, 0x00));
    }

    [Fact]
    public void Disassembles_consecutive_instructions_with_computed_lengths()
    {
        // LDI #$FF (2), PHI R1 (1), LDI #$00 (2), PLO R1 (1)
        byte[] code = [0xF8, 0xFF, 0xB1, 0xF8, 0x00, 0xA1];
        string text = DisassemblerCdp1802.Disassemble(address => code[address], 0, 4);
        Assert.Equal(
            string.Join(Environment.NewLine,
            [
                "$0000: F8 FF       LDI #$FF",
                "$0002: B1          PHI R1",
                "$0003: F8 00       LDI #$00",
                "$0005: A1          PLO R1",
            ]),
            text);
    }

    [Fact]
    public void Covers_every_base_opcode()
    {
        // Every opcode of the base model must disassemble; 0x68 is the explicitly undefined slot.
        for (int opcode = 0; opcode <= 0xFF; opcode++)
        {
            byte[] code = [unchecked((byte)opcode), 0x11, 0x22];
            _ = DisassemblerCdp1802.Disassemble(address => code[address], 0, 1);
        }
    }
}
