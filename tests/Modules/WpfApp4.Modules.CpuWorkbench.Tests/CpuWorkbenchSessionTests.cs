using WpfApp4.Modules.CpuWorkbench;

namespace WpfApp4.Modules.CpuWorkbench.Tests;

public sealed class CpuWorkbenchSessionTests
{
    [Theory]
    [InlineData("1802", "C4", 1)]
    [InlineData("6502", "EA", 1)]
    [InlineData("Z80", "00", 1)]
    [InlineData("6809", "12", 1)]
    [InlineData("68000", "4E71", 2)]
    [InlineData("8080", "00", 1)]
    [InlineData("8085", "00", 1)]
    [InlineData("SM83", "00", 1)]
    [InlineData("8086", "90", 1)]
    [InlineData("286", "90", 1)]
    [InlineData("386", "90", 1)]
    [InlineData("486", "90", 1)]
    public void ExecutesInstructionAtEntry(string profile, string instruction, int size)
    {
        CpuWorkbenchSession session = new(profile);
        byte[] bytes = Convert.FromHexString(instruction);
        session.Load(0x200, bytes, 0x200);
        Assert.Equal(0x200u, session.Pc);
        Assert.False(session.Step().Halted);
        Assert.Equal(0x200u + (uint)size, session.Pc);
    }

    [Fact]
    public void LoadAndStep6502()
    {
        CpuWorkbenchSession session = new();
        session.Load(0x200, [0xA9, 0x42, 0xEA], 0x200);
        Assert.False(session.Step().Halted);
        Assert.Equal(0x202u, session.Pc);
        Assert.Equal(0x42u, session.ReadRegisters().Single(r => r.Name == "A").Value);
        Assert.True(session.ToggleBreakpoint(0x202));
        Assert.True(session.AtBreakpoint);
    }

    [Fact]
    public void InvalidLoadLeavesMemoryAndPcUnchanged()
    {
        CpuWorkbenchSession session = new();
        session.Load(0x200, [0xEA], 0x200);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Load(0xFFFF, [1, 2], 0));
        Assert.Equal(0x200u, session.Pc);
        Assert.Equal((byte)0xEA, session.Read(0x200));
    }
}
