using WpfApp4.Emu.Cpu.Cdp1802;
using CpuSnapshot = WpfApp4.Emu.Cpu.Cdp1802.CpuSnapshot;
using WpfApp4.Emu.Cpu.Cdp1802.Handlers;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Regression tests for the first CDP1802 processor mock.</summary>
public sealed class Cdp1802MockTests
{
    [Fact]
    public void Minimal_program_executes_ldi_str_then_idl()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        memory.Write(2, 0x51);
        memory.Write(3, 0x00);
        var initialState = new CpuState();
        initialState.Registers[1] = 0x0100;
        var cpu = new Cpu(memory, initialState);

        Assert.Equal(9, cpu.Step().Clocks);
        Assert.Equal(8, cpu.Step().Clocks);
        Assert.Equal(8, cpu.Step().Clocks);
        Assert.Equal(8, cpu.Step().Clocks);
        Assert.Equal(8, cpu.Step().Clocks);
        Assert.Equal(8, cpu.Step().Clocks);
        Assert.Equal(8, cpu.Step().Clocks);

        Assert.Equal((byte)0x42, cpu.State.D);
        Assert.Equal((byte)0x42, memory.Read(0x0100));
        Assert.Equal((ushort)4, cpu.State.Registers[0]);
        Assert.Equal((ushort)0x0100, cpu.State.Registers[1]);
        Assert.True(cpu.State.IsIdle);
        Assert.Equal(StepStatus.Executed, cpu.Step().Status);
    }

    [Fact]
    public void Run_does_not_start_cycle_when_budget_is_too_small()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        var cpu = new Cpu(memory);

        var result = cpu.Run(8);

        Assert.Equal(0, result.Clocks);
        Assert.Equal(StepStatus.BudgetExhausted, result.Status);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
        Assert.Equal(0, cpu.State.TotalClocks);
    }

    [Fact]
    public void Unsupported_opcode_fetches_then_reports_trap()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = new Cpu(memory);

        cpu.Step();
        var fetch = cpu.Step();
        var trapped = cpu.Step();

        Assert.Equal(StepStatus.Executed, fetch.Status);
        Assert.Equal(8, fetch.Clocks);
        Assert.Equal(StepStatus.Trapped, trapped.Status);
        Assert.Equal(0, trapped.Clocks);
        Assert.Equal((byte)0x68, cpu.State.TrapOpcode);
    }

    [Fact]
    public void Reset_prepares_init_and_keeps_non_reset_fields()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var cpu = new Cpu(memory);
        cpu.State.D = 0x5A;
        cpu.State.DF = true;
        cpu.State.Registers[3] = 0x1234;
        cpu.Step();
        cpu.State.Trap = new TrapInfo("CDP1802", 0x0000, 0x01);

        cpu.Reset();

        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
        Assert.Null(cpu.State.TrapOpcode);
        Assert.False(cpu.State.Q);
        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.True(cpu.State.DF);
        Assert.Equal((ushort)0x1234, cpu.State.Registers[3]);
    }

    [Fact]
    public void Snapshot_restore_resumes_the_same_cycle_trace()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        memory.Write(2, 0x51);
        var reference = new Cpu(memory);
        reference.Step();
        reference.Step();

        var snapshot = reference.Snapshot();
        var resumed = new Cpu(memory);
        resumed.Restore(snapshot);
        Assert.Equal(snapshot.TotalClocks, resumed.State.TotalClocks);

        var direct = new Cpu(memory);
        direct.Step();
        direct.Step();
        direct.Step();
        direct.Step();
        resumed.Step();
        resumed.Step();

        Assert.Equal(direct.State.D, resumed.State.D);
        Assert.Equal(direct.State.Opcode, resumed.State.Opcode);
        Assert.Equal(direct.State.TotalClocks, resumed.State.TotalClocks);
    }

    [Fact]
    public void Restore_rejects_an_incompatible_registry_signature()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var snapshot = new Cpu(memory).Snapshot();
        var custom = OpcodeRegistryBuilder.Empty()
            .Register(0xF8, LdiHandler.Handle)
            .Finish();

        var other = new Cpu(memory, registry: custom);

        Assert.Throws<ArgumentException>(() => other.Restore(snapshot));
    }

    [Fact]
    public void Restore_rejects_registries_with_different_register_bindings()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var targetOne = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x5, _ => StrHandler.ForRegister(1))
            .Finish();
        var targetTwo = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x5, _ => StrHandler.ForRegister(2))
            .Finish();
        var snapshot = new Cpu(memory, registry: targetOne).Snapshot();
        var other = new Cpu(memory, registry: targetTwo);

        Assert.Throws<ArgumentException>(() => other.Restore(snapshot));
    }

    [Fact]
    public void Restore_rejects_invalid_register_selectors()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var cpu = new Cpu(memory);
        var valid = cpu.Snapshot();
        var invalid = new CpuSnapshot(
            valid.Model,
            valid.Profile,
            valid.RegistrySignature,
            valid.MemorySignature,
            valid.Registers.Span,
            valid.InternalRam.Span,
            valid.InternalRomFingerprint,
            valid.D,
            valid.DF,
            200,
            valid.X,
            valid.IE,
            valid.I,
            valid.N,
            valid.Q,
            valid.T,
            valid.Cycle,
            valid.NextCycle,
            valid.Mode,
            valid.Stage,
            valid.TempHigh,
            valid.TempLow,
            valid.ExtendedPrefixPending,
            valid.Counter,
            valid.CounterHolding,
            valid.CounterPrescaler,
            valid.CounterMode,
            valid.CounterInterrupt,
            valid.CounterInterruptEnable,
            valid.ExternalInterruptEnable,
            valid.ToggleQ,
            valid.Dma,
            valid.Opcode,
            valid.ExtendedOpcode,
            valid.TrapOpcode,
            valid.TrapAddress,
            valid.TotalClocks,
            valid.IsIdle);

        Assert.Throws<ArgumentException>(() => cpu.Restore(invalid));
    }

    [Fact]
    public void Restore_rejects_incompatible_profile()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var snapshot = new Cpu(memory, profile: Cdp1802Profile.MameCompatibility).Snapshot();

        var hardware = new Cpu(memory);

        Assert.Throws<ArgumentException>(() => hardware.Restore(snapshot));
    }
}
