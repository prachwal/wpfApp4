using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

public sealed class SharedContractsTests
{
    [Fact]
    public void Shared_snapshot_round_trips_registers_cycles_and_trap()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = new Cpu(memory);
        cpu.Run(100);
        cpu.State.Registers[5] = 0x1234;
        ICpuCore core = cpu;
        var snapshot = core.Capture();
        cpu.State.Registers[5] = 0;
        cpu.Reset();

        core.Restore(snapshot);

        Assert.Equal(0x1234, cpu.State.Registers[5]);
        Assert.Equal((byte)0x68, cpu.State.TrapOpcode);
        Assert.True(core.Halted);
        Assert.Equal(cpu.State.TotalClocks, core.TotalCycles);
    }

    [Fact]
    public void Shared_snapshot_rejects_another_cpu_model()
    {
        ICpuCore cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());
        var snapshot = cpu.Capture() with { CpuName = "other" };
        Assert.Throws<ArgumentException>(() => cpu.Restore(snapshot));
    }

    [Fact]
    public void Shared_snapshot_restores_variant_internal_ram()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), variant: CpuVariant.Cdp1805Ac);
        var ram = cpu.VariantMemory!;
        ram.Write(cpu.Variant.RamStart, 0xA5);
        ICpuCore core = cpu;
        var snapshot = core.Capture();
        ram.Write(cpu.Variant.RamStart, 0x11);

        core.Restore(snapshot);

        Assert.Equal((byte)0xA5, ram.Read(cpu.Variant.RamStart));
    }

    [Fact]
    public void Debug_registers_and_instruction_step_follow_the_cpu()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        var cpu = new Cpu(memory);
        IDebuggableCpu debugger = cpu;
        debugger.SetRegister("R3", 0x1234);
        Assert.Equal(0x1234, debugger.GetRegister("r3"));
        Assert.Equal(23, debugger.Registers.Count);
        debugger.Step(); // initialization cycle
        var result = debugger.Step();
        Assert.True(result.Cycles > 0);
        Assert.Equal(0x42, debugger.GetRegister("D"));
        Assert.Equal(2u, debugger.ProgramCounter);
    }

    [Fact]
    public void Machine_initializes_executes_idle_and_keeps_clocking()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var cpu = new Cpu(memory);
        var machine = new Machine(cpu, memory, [], new MachineTiming(1_000_000));

        Assert.Equal(9, machine.RunInstruction());
        Assert.Equal(16, machine.RunInstruction());
        Assert.True(cpu.State.IsIdle);
        Assert.Equal(8, machine.RunInstruction());
        Assert.True(cpu.State.IsIdle);
    }

    [Fact]
    public void Machine_applies_reset_and_resumes_after_pin_changes()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins();
        var cpu = new Cpu(memory, pins: pins);
        var machine = new Machine(cpu, memory, [], new MachineTiming(1_000_000));
        machine.RunInstruction();
        cpu.State.Q = true;
        pins.WaitHigh = false;
        Assert.Equal(0, machine.RunInstruction());
        Assert.Equal(CpuMode.Pause, cpu.State.Mode);
        pins.WaitHigh = true;
        Assert.True(machine.RunInstruction() > 0);
        pins.ClearHigh = false;
        Assert.Equal(0, machine.RunInstruction());
        Assert.Equal(CpuMode.Reset, cpu.State.Mode);
        Assert.False(cpu.State.Q);
        pins.ClearHigh = true;
        Assert.Equal(9, machine.RunInstruction());
    }

    [Fact]
    public void Machine_can_advance_devices_while_pause_is_held()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { WaitHigh = false };
        var cpu = new Cpu(memory, pins: pins);
        var machine = new Machine(cpu, memory, [], new MachineTiming(1_000_000), continueWhenHalted: true);
        Assert.Equal(8, machine.Run(1, CancellationToken.None).CyclesExecuted);
        Assert.Equal(8, cpu.TotalCycles);
    }
}
