using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcDisassemblerSystemTests
{
    [Theory]
    [InlineData("8CE0", "DB $8C,$E0")]
    [InlineData("8EE8", "DB $8E,$E8")]
    [InlineData("8EC8", "DB $8E,$C8")]
    [InlineData("0F01C0", "DB $0F,$01,$C0")]
    [InlineData("0F01F8", "DB $0F,$01,$F8")]
    [InlineData("0F00F0", "DB $0F,$00,$F0")]
    public void InstructionsInvalidOn286KeepFollowingInstruction(string code, string expected)
    {
        byte[] bytes = [.. Convert.FromHexString(code), 0xF4];
        string listing = Pc8086Disassembler.Disassemble(0, 2, address => bytes[address], is80286: true);
        Assert.Contains(expected, listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("8CE0", "MOV AX,FS")]
    [InlineData("8EE8", "MOV GS,AX")]
    public void SegmentRegistersAreAvailableOn386(string code, string expected)
    {
        byte[] bytes = Convert.FromHexString(code);
        Assert.Contains(expected, Pc386Disassembler.Disassemble(0, 1, address => bytes[address]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0F06", "CLTS")]
    [InlineData("0F00D0", "LLDT AX")]
    [InlineData("0F011E3412", "LIDT [$1234]")]
    [InlineData("0F02C1", "LAR AX,CX")]
    [InlineData("0F03C1", "LSL AX,CX")]
    [InlineData("660F01E0", "SMSW EAX")]
    [InlineData("0F20C0", "MOV EAX,CR0")]
    [InlineData("0F22D9", "MOV CR3,ECX")]
    [InlineData("0F21F0", "MOV EAX,DR6")]
    [InlineData("0F23F9", "MOV DR7,ECX")]
    [InlineData("0F24F2", "MOV EDX,TR6")]
    [InlineData("0F26FB", "MOV TR7,EBX")]
    [InlineData("0FA0", "PUSH FS")]
    [InlineData("0FA1", "POP FS")]
    [InlineData("0FA8", "PUSH GS")]
    [InlineData("0FA9", "POP GS")]
    [InlineData("8CE0", "MOV AX,FS")]
    [InlineData("8EE8", "MOV GS,AX")]
    [InlineData("0FB246FE", "LSS AX,[BP-$2]")]
    [InlineData("0FB4063412", "LFS AX,[$1234]")]
    [InlineData("0FB507", "LGS AX,[BX]")]
    [InlineData("0FA3C8", "BT AX,CX")]
    [InlineData("0FBAE805", "BTS AX,#$05")]
    [InlineData("0FBCC1", "BSF AX,CX")]
    public void InstructionsMatch386Execution(string code, string expected)
    {
        byte[] bytes = Convert.FromHexString(code);
        string listing = Pc386Disassembler.Disassemble(0, 1, address => bytes[address]);
        Assert.Contains(expected, listing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0F08", "INVD")]
    [InlineData("0F09", "WBINVD")]
    [InlineData("0F013F", "INVLPG [BX]")]
    [InlineData("0F24D8", "MOV EAX,TR3")]
    [InlineData("0FB0C8", "CMPXCHG AL,CL")]
    [InlineData("0FC1C8", "XADD AX,CX")]
    [InlineData("0FC8", "BSWAP EAX")]
    public void InstructionsRequire486(string code, string expected)
    {
        byte[] bytes = Convert.FromHexString(code);
        string listing = Pc386Disassembler.Disassemble(0, 1, address => bytes[address], is486: true);
        Assert.Contains(expected, listing, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsupportedOpcodesAndModelsRemainUnknown()
    {
        foreach (string code in new[] { "0F08", "0F09", "0F013F", "0F24D8", "0FB0C8", "0FC1C8", "0FC8", "0FA2", "0F31", "0F40", "0F1F" })
        {
            byte[] bytes = Convert.FromHexString(code);
            Assert.Contains("DB $0F", Pc386Disassembler.Disassemble(0, 1, address => bytes[address]), StringComparison.Ordinal);
        }
        byte[] cpuid = [0x0F, 0xA2];
        Assert.Contains("CPUID", Pc386Disassembler.Disassemble(0, 1, address => cpuid[address], is486: true, supportsCpuid: true), StringComparison.Ordinal);
    }

    [Fact]
    public void SystemOperandsConsumeSibDisplacementAndKeepFollowingInstruction()
    {
        byte[] bytes = [0x67, 0x0F, 0xB4, 0x44, 0x8D, 0xF0, 0x0F, 0x21, 0xF0, 0xF4];
        string listing = Pc386Disassembler.Disassemble(0, 3, address => bytes[address]);
        Assert.Contains("LFS AX,[EBP+ECX*4-$10]", listing, StringComparison.Ordinal);
        Assert.Contains("$00000006:", listing, StringComparison.Ordinal);
        Assert.Contains("MOV EAX,DR6", listing, StringComparison.Ordinal);
        Assert.Contains("$00000009:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }
}
