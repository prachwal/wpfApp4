using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class Pc8086PhysicalAddressTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsAndListsFullPhysicalAddressesAcross64KiBBoundary(bool is80286)
    {
        const uint start = 0x1FFFE;
        byte[] program = [0xB8, 0x34, 0x12, 0xF4];
        List<uint> reads = [];
        string listing = Pc8086Disassembler.Disassemble(start, 2, address =>
        {
            reads.Add(address);
            return program[address - start];
        }, is80286);

        Assert.Contains("$1FFFE:", listing, StringComparison.Ordinal);
        Assert.Contains("MOV AX,#$1234", listing, StringComparison.Ordinal);
        Assert.Contains("$20001:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
        Assert.Contains(0x20000u, reads);
        Assert.All(reads, address => Assert.InRange(address, start, 0x20001u));
    }

    [Theory]
    [InlineData(0x12345u, "E9FCFF", "JMP $12344")]
    [InlineData(0x1FFFEu, "EB00", "JMP $20000")]
    [InlineData(0x10000u, "EBFC", "JMP $FFFE")]
    public void RelativeTargetsUseSignedDisplacementsAcrossPhysicalBoundaries(uint start, string code, string expected)
    {
        byte[] program = Convert.FromHexString(code);
        string listing = Pc8086Disassembler.Disassemble(start, 1, address => program[address - start], is80286: true);

        Assert.Contains(expected, listing, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionDisassemblesTheRequestedBiosAddress()
    {
        using PcEmulatorSessionTests fixture = new();
        PcEmulatorSession session = fixture.Session(program: [0xB8, 0x34, 0x12, 0xF4]);
        session.PowerCycle();

        string listing = session.DisassembleAt(0xFE000, 2);

        Assert.Contains("$FE000:", listing, StringComparison.Ordinal);
        Assert.Contains("MOV AX,#$1234", listing, StringComparison.Ordinal);
        Assert.Contains("$FE003:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }
}
