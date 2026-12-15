using WpfApp4.Emu.Cpu.Cdp1802;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Tests for the CPU state model and the simple memory bus.</summary>
public sealed class CpuStateTests
{
    [Fact]
    public void New_state_starts_in_init_with_sixteen_registers()
    {
        var state = new CpuState();

        Assert.Equal(16, state.Registers.Length);
        Assert.Equal(MachineCycle.Init, state.Cycle);
        Assert.Equal(MachineCycle.S0, state.NextCycle);
        Assert.Equal((byte)0, state.P);
        Assert.Equal((byte)0, state.X);
        Assert.False(state.IE);
        Assert.False(state.Q);
        Assert.Null(state.TrapOpcode);
        Assert.Equal(0, state.TotalClocks);
    }
}
