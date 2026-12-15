using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>End-to-end tests for the minimal program and the trap policy.</summary>
public sealed class MinimalProgramTests
{
    [Fact]
    public void Program_trace_reports_s0_and_s1_per_instruction()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x11);
        memory.Write(2, 0x00);
        var trace = new List<MachineCycle>();
        var cpu = new Cpu(memory, observer: new TraceObserver(trace));

        cpu.Run(100);

        Assert.Equal(
            new[]
            {
                MachineCycle.Init,
                MachineCycle.S0,
                MachineCycle.S1,
                MachineCycle.S0,
                MachineCycle.S1,
            },
            trace.Take(5));
        Assert.All(trace.Skip(5), cycle => Assert.Equal(MachineCycle.S1, cycle));
    }

    [Fact]
    public void Unsupported_opcode_keeps_the_fetch_and_traps_the_next_step()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = new Cpu(memory);

        cpu.Step();
        var fetch = cpu.Step();
        var trapped = cpu.Step();

        Assert.Equal(StepStatus.Executed, fetch.Status);
        Assert.Equal(StepStatus.Trapped, trapped.Status);
        Assert.Equal((byte)0x68, cpu.State.TrapOpcode);
    }

    [Fact]
    public void Trap_survives_until_reset()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = new Cpu(memory);
        cpu.Run(100);

        Assert.Equal(StepStatus.Trapped, cpu.Step().Status);

        cpu.Reset();

        Assert.Null(cpu.State.TrapOpcode);
        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
    }

    private sealed class TraceObserver : ICycleObserver
    {
        private readonly List<MachineCycle> trace;

        public TraceObserver(List<MachineCycle> trace) => this.trace = trace;

        public void OnCycleStart(in CycleContext context)
        {
        }

        public void OnCycleEnd(in StepResult result) => trace.Add(result.Cycle);
    }
}
