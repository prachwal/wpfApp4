using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Snapshot value semantics and trap propagation.</summary>
public sealed class CpuSnapshotTests
{
    [Fact]
    public void Snapshot_registers_are_independent_of_the_live_state()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());
        cpu.State.Registers[2] = 0x1234;

        var snapshot = cpu.Snapshot();
        cpu.State.Registers[2] = 0x9999;

        Assert.Equal((ushort)0x1234, snapshot.Registers.Span[2]);
    }

    [Fact]
    public void Snapshot_keeps_the_pending_trap_and_restore_recovers_it()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = new Cpu(memory);
        cpu.Run(100);
        var snapshot = cpu.Snapshot();

        var restored = new Cpu(memory);
        restored.Restore(snapshot);

        Assert.NotNull(restored.State.Trap);
        Assert.Equal((byte)0x68, restored.State.TrapOpcode);
        Assert.Equal(snapshot.TrapAddress, restored.State.Trap!.Address);
        Assert.Equal(StepStatus.Trapped, restored.Step().Status);
    }

    [Fact]
    public void Reset_clears_the_trap_but_keeps_data_registers()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = new Cpu(memory);
        cpu.Run(100);
        cpu.State.D = 0x5A;

        cpu.Reset();

        Assert.Null(cpu.State.Trap);
        Assert.Equal((byte)0x5A, cpu.State.D);
    }
}
