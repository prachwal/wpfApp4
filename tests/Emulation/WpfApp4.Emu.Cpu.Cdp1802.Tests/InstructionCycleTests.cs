using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Machine-cycle counts and multi-stage continuation tests.</summary>
public sealed class InstructionCycleTests
{
    [Fact]
    public void Short_branch_costs_two_cycles_regardless_of_the_condition()
    {
        var taken = RunBranchRaw(0x30);
        var notTaken = RunBranchRaw(0x3A);

        Assert.Equal(16, taken.Clocks);
        Assert.Equal(16, notTaken.Clocks);
        Assert.Equal(MachineCycle.S0, taken.NextCycle);
        Assert.Equal(MachineCycle.S0, notTaken.NextCycle);
    }

    [Fact]
    public void Long_branch_costs_three_cycles()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x00);
        var cpu = Start(memory, 1, 0x0200);

        var context = RunStages(cpu, 3);

        Assert.Equal(24, context.Clocks);
        Assert.Equal(MachineCycle.S1, context.Stages[1]);
        Assert.Equal(MachineCycle.S1, context.Stages[2]);
    }

    [Fact]
    public void Nop_costs_three_cycles_without_moving_the_program_counter()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC4);
        var cpu = Start(memory, 1, 0x0200);
        var pcAfterFetch = (ushort)0;

        var clocks = 0;
        clocks += cpu.Step().Clocks;
        clocks += cpu.Step().Clocks;
        pcAfterFetch = cpu.State.Registers[1];
        clocks += cpu.Step().Clocks;

        Assert.Equal((ushort)0x0201, pcAfterFetch);
        Assert.Equal((ushort)0x0201, cpu.State.Registers[1]);
        Assert.Equal(24, clocks);
    }

    [Fact]
    public void Long_skip_costs_three_cycles()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC8);
        var cpu = Start(memory, 1, 0x0200);

        var context = RunStages(cpu, 3);

        Assert.Equal(24, context.Clocks);
        Assert.Equal((ushort)0x0203, cpu.State.Registers[1]);
    }

    [Fact]
    public void Sep_costs_two_cycles_like_every_two_byte_instruction()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xD2);
        var cpu = new Cpu(memory);
        cpu.Step();

        var fetch = cpu.Step();
        var execute = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal(MachineCycle.S1, execute.Cycle);
        Assert.Equal(16, fetch.Clocks + execute.Clocks);
        Assert.Equal((byte)2, cpu.State.P);
        Assert.Equal(25, cpu.State.TotalClocks);
    }

    [Fact]
    public void Snapshot_between_stages_keeps_the_temporary_address_byte()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x40);
        var reference = Start(memory, 1, 0x0200);
        reference.Step();
        reference.Step();
        var snapshot = reference.Snapshot();
        reference.Step();
        var expectedPc = reference.State.Registers[1];

        var resumed = Start(memory, 1, 0x0200);
        resumed.Restore(snapshot);
        resumed.Step();

        Assert.Equal((byte)1, snapshot.Stage);
        Assert.Equal((byte)0x03, snapshot.TempHigh);
        Assert.Equal((ushort)0x0340, expectedPc);
        Assert.Equal(expectedPc, resumed.State.Registers[1]);
        Assert.Equal((byte)0, resumed.State.TempHigh);
    }

    [Fact]
    public void Idle_keeps_the_stage_stable()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var cpu = new Cpu(memory);
        cpu.Run(200);

        Assert.True(cpu.State.IsIdle);
        Assert.Equal((byte)0, cpu.State.Stage);
    }

    [Fact]
    public void Trace_reports_the_stage_of_each_s1_cycle()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x40);
        var observer = new WpfApp4.Emu.Cpu.Cdp1802.Trace.CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);
        cpu.Step();
        cpu.State.P = 1;
        cpu.State.Registers[1] = 0x0200;
        cpu.Step();
        cpu.Step();
        cpu.Step();

        var entries = observer.Capture().Entries.ToArray();
        Assert.Equal((byte)0, entries[2].Stage);
        Assert.Equal((byte)1, entries[3].Stage);
    }

    [Fact]
    public void Program_counter_wraps_on_long_branch()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x00);
        memory.Write(0x0202, 0x00);
        var cpu = Start(memory, 1, 0x0200);

        RunStages(cpu, 3);

        Assert.Equal((ushort)0x0000, cpu.State.Registers[1]);
    }

    private static (int Clocks, MachineCycle NextCycle) RunBranchRaw(byte opcode)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, opcode);
        memory.Write(0x0201, 0x10);
        var cpu = Start(memory, 1, 0x0200);
        var clocks = cpu.Step().Clocks + cpu.Step().Clocks;
        return (clocks, cpu.Step().Cycle);
    }

    private static (int Clocks, MachineCycle[] Stages) RunStages(Cpu cpu, int steps)
    {
        var stages = new MachineCycle[steps];
        var clocks = 0;
        for (var index = 0; index < steps; index++)
        {
            var result = cpu.Step();
            stages[index] = result.Cycle;
            clocks += result.Clocks;
        }

        return (clocks, stages);
    }

    private static Cpu Start(CompiledMemoryMap memory, byte p, ushort address)
    {
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.P = p;
        cpu.State.Registers[p] = address;
        return cpu;
    }
}
