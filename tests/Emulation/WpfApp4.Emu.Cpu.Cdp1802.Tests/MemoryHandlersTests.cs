using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>X-selector memory transfers and their trace ordering.</summary>
public sealed class MemoryHandlersTests
{
    [Fact]
    public void Ldx_reads_through_x_without_incrementing()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF0);
        memory.Write(1, 0x00);
        memory.Write(0x0300, 0x77);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 3;
        cpu.State.Registers[3] = 0x0300;
        cpu.Run(100);

        Assert.Equal((byte)0x77, cpu.State.D);
        Assert.Equal((ushort)0x0300, cpu.State.Registers[3]);
    }

    [Fact]
    public void Ldxa_reads_and_increments_rx()
    {
        var (cpu, _) = RunProgram(0x72, state =>
        {
            state.X = 2;
            state.Registers[2] = 0x0200;
        });

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((ushort)0x0201, cpu.State.Registers[2]);
    }

    [Fact]
    public void Ldxa_wraps_rx_at_ffff()
    {
        var (cpu, _) = RunProgram(
            0x72,
            state =>
            {
                state.X = 4;
                state.Registers[4] = 0xFFFF;
            },
            memoryAddress: 0xFFFF);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((ushort)0x0000, cpu.State.Registers[4]);
    }

    [Fact]
    public void Stxd_stores_and_decrements_rx()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x73);
        memory.Write(1, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 5;
        cpu.State.Registers[5] = 0x0300;
        cpu.State.D = 0x99;
        cpu.Run(100);

        Assert.Equal((byte)0x99, memory.Read(0x0300));
        Assert.Equal((ushort)0x02FF, cpu.State.Registers[5]);
    }

    [Fact]
    public void Stxd_wraps_rx_at_zero()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x73);
        memory.Write(1, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 6;
        cpu.State.Registers[6] = 0x0000;
        cpu.State.D = 0x11;
        cpu.Run(100);

        Assert.Equal((byte)0x11, memory.Read(0x0000));
        Assert.Equal((ushort)0xFFFF, cpu.State.Registers[6]);
    }

    [Fact]
    public void Irx_increments_rx_and_wraps()
    {
        var (wrapped, _) = RunProgram(0x60, state =>
        {
            state.X = 1;
            state.Registers[1] = 0xFFFF;
        });
        var (plain, _) = RunProgram(0x60, state =>
        {
            state.X = 1;
            state.Registers[1] = 0x0010;
        });

        Assert.Equal((ushort)0x0000, wrapped.State.Registers[1]);
        Assert.Equal((ushort)0x0011, plain.State.Registers[1]);
    }

    [Fact]
    public void X_equal_to_p_reads_through_the_program_counter_register()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF0);
        memory.Write(1, 0xA5);
        memory.Write(2, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 0;
        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)0xA5, cpu.State.D);
        Assert.Equal((ushort)0x0001, cpu.State.Registers[0]);
    }

    [Fact]
    public void N_equal_to_p_shares_the_program_counter_register()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0x41);
        memory.Write(0x0201, 0x7E);
        memory.Write(0x0202, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.P = 1;
        cpu.State.Registers[1] = 0x0200;
        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)0x7E, cpu.State.D);
        Assert.Equal((ushort)0x0202, cpu.State.Registers[1]);
    }

    [Fact]
    public void Immediate_operand_loads_into_d_and_advances_pc()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        memory.Write(2, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)0x42, cpu.State.D);
        Assert.Equal((ushort)0x0002, cpu.State.Registers[0]);
    }

    [Fact]
    public void Trace_records_the_address_before_the_increment()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x41);
        memory.Write(1, 0x00);
        var state = new CpuState();
        state.Registers[1] = 0x0200;
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, state, observer: observer);

        cpu.Step();
        cpu.Step();
        cpu.Step();

        var entries = observer.Capture().Entries.ToArray();
        var transfers = entries[2].Transfers.ToArray();
        Assert.Single(transfers);
        Assert.Equal(TraceTransferKind.Read, transfers[0].Kind);
        Assert.Equal((ushort)0x0200, transfers[0].Address);
        Assert.Equal((ushort)0x0201, cpu.State.Registers[1]);
    }

    [Fact]
    public void Stxd_trace_records_the_old_address_before_the_decrement()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x73);
        memory.Write(1, 0x00);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);
        cpu.Step();
        cpu.State.X = 5;
        cpu.State.Registers[5] = 0x0300;
        cpu.State.D = 0x99;
        cpu.Step();
        cpu.Step();

        var transfers = observer.Capture().Entries.ToArray()[2].Transfers.ToArray();
        Assert.Single(transfers);
        Assert.Equal(TraceTransferKind.Write, transfers[0].Kind);
        Assert.Equal((ushort)0x0300, transfers[0].Address);
        Assert.Equal((byte)0x99, transfers[0].Value);
        Assert.Equal((ushort)0x02FF, cpu.State.Registers[5]);
    }

    [Fact]
    public void Ldxa_trace_records_the_address_before_the_increment()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x72);
        memory.Write(1, 0x00);
        memory.Write(0x0200, 0x5A);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);
        cpu.Step();
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0200;
        cpu.Step();
        cpu.Step();

        var transfers = observer.Capture().Entries.ToArray()[2].Transfers.ToArray();
        Assert.Single(transfers);
        Assert.Equal(TraceTransferKind.Read, transfers[0].Kind);
        Assert.Equal((ushort)0x0200, transfers[0].Address);
        Assert.Equal((ushort)0x0201, cpu.State.Registers[2]);
    }

    private static (Cpu Cpu, CompiledMemoryMap Memory) RunProgram(
        byte opcode,
        Action<CpuState> configure,
        ushort memoryAddress = 0x0200)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, 0x00);
        memory.Write(memoryAddress, 0x5A);
        var cpu = new Cpu(memory);
        cpu.Step();
        configure(cpu.State);
        cpu.Run(100);
        return (cpu, memory);
    }
}
