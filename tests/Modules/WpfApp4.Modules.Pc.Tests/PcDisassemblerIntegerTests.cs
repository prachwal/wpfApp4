using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcDisassemblerIntegerTests
{
    [Theory]
    [InlineData("9A78563412", "CALL FAR $1234:5678")]
    [InlineData("669A785634123412", "CALL FAR $1234:12345678")]
    [InlineData("EA78563412", "JMP FAR $1234:5678")]
    [InlineData("FF1F", "CALL FAR [BX]")]
    [InlineData("FF2F", "JMP FAR [BX]")]
    [InlineData("FFD0", "CALL AX")]
    [InlineData("FFE0", "JMP AX")]
    [InlineData("FF37", "PUSH [BX]")]
    [InlineData("FE07", "INC [BX]")]
    [InlineData("FF0F", "DEC [BX]")]
    [InlineData("C1E003", "SHL AX,#$03")]
    [InlineData("66D3F8", "SAR EAX,CL")]
    [InlineData("D066FE", "SHL [BP-$2],1")]
    [InlineData("C0448DF0", "ROL [SI-$73],#$F0")]
    [InlineData("6766C1448DF004", "ROL [EBP+ECX*4-$10],#$04")]
    [InlineData("680034", "PUSH #$3400")]
    [InlineData("6AFE", "PUSH #$FFFE")]
    [InlineData("666AFE", "PUSH #$FFFFFFFE")]
    [InlineData("69C27856", "IMUL AX,DX,#$5678")]
    [InlineData("6BC2FE", "IMUL AX,DX,#$FFFE")]
    [InlineData("8F07", "POP [BX]")]
    [InlineData("6650", "PUSH EAX")]
    [InlineData("1F", "POP DS")]
    [InlineData("669C", "PUSHFD")]
    [InlineData("C8341202", "ENTER $1234,$02")]
    [InlineData("C9", "LEAVE")]
    [InlineData("87C1", "XCHG CX,AX")]
    [InlineData("6601D8", "ADD EAX,EBX")]
    [InlineData("D40A", "AAM $0A")]
    [InlineData("CA3412", "RETF $1234")]
    [InlineData("CB", "RETF")]
    [InlineData("E4A0", "IN AL,$A0")]
    [InlineData("66E5A0", "IN EAX,$A0")]
    [InlineData("E6A0", "OUT $A0,AL")]
    [InlineData("EF", "OUT DX,AX")]
    [InlineData("6C", "INSB")]
    [InlineData("666D", "INSD")]
    [InlineData("6E", "OUTSB")]
    [InlineData("666F", "OUTSD")]
    [InlineData("66A5", "MOVSD")]
    [InlineData("F3AB", "STOSW")]
    [InlineData("A87F", "TEST AL,#$7F")]
    [InlineData("66A978563412", "TEST EAX,#$12345678")]
    [InlineData("F6C87F", "TEST AL,#$7F")]
    [InlineData("E8FDFF", "CALL $00000000")]
    [InlineData("66E9FAFFFFFF", "JMP $00000000")]
    [InlineData("0F84FCFF", "JE $00000000")]
    [InlineData("E2FE", "LOOP $00000000")]
    [InlineData("67E3FD", "JECXZ $00000000")]
    public void InstructionsConsumeTheirOperands(string code, string expected)
    {
        byte[] bytes = Convert.FromHexString(code + "F4");
        string listing = Pc386Disassembler.Disassemble(0, 2, address => bytes[address]);

        Assert.Contains(expected, listing, StringComparison.Ordinal);
        Assert.Contains($"${bytes.Length - 1:X8}:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FFD8")]
    [InlineData("FFE8")]
    [InlineData("FED0")]
    [InlineData("8DC0")]
    [InlineData("62C0")]
    [InlineData("C6C8")]
    public void InvalidGroupFormsDoNotConsumeTheFollowingInstruction(string code)
    {
        byte[] bytes = Convert.FromHexString(code + "F4");
        string listing = Pc386Disassembler.Disassemble(0, 2, address => bytes[address]);

        Assert.Contains("DB $", listing, StringComparison.Ordinal);
        Assert.Contains("$00000002:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }
}
