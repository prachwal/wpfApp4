using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Tests for the T-state budget of <see cref="Cpu.Run"/>.</summary>
public sealed class CycleBudgetTests
{
    [Fact]
    public void Zero_budget_does_nothing()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        var result = cpu.Run(0);

        Assert.Equal(0, result.Clocks);
        Assert.Equal(StepStatus.BudgetExhausted, result.Status);
        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
    }

    [Fact]
    public void Negative_budget_is_rejected_before_touching_state()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        Assert.Throws<ArgumentOutOfRangeException>(() => cpu.Run(-1));
        Assert.Equal(0, cpu.State.TotalClocks);
        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
    }

    [Fact]
    public void Insufficient_budget_does_not_start_the_cycle()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        var cpu = new Cpu(memory);
        cpu.Step();

        var result = cpu.Run(7);

        Assert.Equal(0, result.Clocks);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
    }

    [Fact]
    public void Budget_covers_only_whole_cycles()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        var result = cpu.Run(10);

        Assert.Equal(9, result.Clocks);
        Assert.Equal(StepStatus.BudgetExhausted, result.Status);
        Assert.Equal(9, cpu.State.TotalClocks);
    }
}
