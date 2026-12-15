using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Execution of the 68 extension instructions, their stages and cycle counts.</summary>
public sealed class ExtendedHandlersTests
{
    [Fact]
    public void Extended_instruction_uses_two_S0_fetches_and_three_S1_stages()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        memory.Write(1, 0xC3);
        memory.Write(2, 0x12);
        memory.Write(3, 0x34);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer, registry: Cdp1804ExtendedRegistry.CreateFull());
        cpu.Step();

        var first = cpu.Step();

        Assert.Equal(MachineCycle.S0, first.Cycle);
        Assert.Equal((byte)0x68, first.Opcode);
        Assert.True(cpu.State.ExtendedPrefixPending);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);

        var second = cpu.Step();

        Assert.Equal(MachineCycle.S0, second.Cycle);
        Assert.Equal((byte)0xC3, cpu.State.ExtendedOpcode);
        Assert.False(cpu.State.ExtendedPrefixPending);
        Assert.Equal(MachineCycle.S1, cpu.State.Cycle);

        var stages = new List<byte>();
        while (cpu.State.Cycle != MachineCycle.S0)
        {
            stages.Add(cpu.State.Stage);
            var result = cpu.Step();
            Assert.Equal(StepStatus.Executed, result.Status);
        }

        Assert.Equal(new byte[] { 0, 1, 2 }, stages);
        Assert.Equal((ushort)0x1234, cpu.State.Registers[3]);
        var entries = observer.Capture().Entries.ToArray();
        Assert.Equal(MachineCycle.S0, entries[1].Cycle);
        Assert.Equal(MachineCycle.S0, entries[2].Cycle);
        Assert.Equal(3, entries.Count(entry => entry.Cycle == MachineCycle.S1));
    }

    [Fact]
    public void Undefined_extension_traps_after_its_fetch_cycle()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        memory.Write(1, 0x4F);
        var cpu = new Cpu(memory, registry: Cdp1804ExtendedRegistry.CreateFull());
        cpu.Step();
        cpu.Step();
        var fetch = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal((byte)0x4F, cpu.State.TrapOpcode);
        Assert.Equal((ushort)1, cpu.State.Trap?.Address);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);

        var trapped = cpu.Step();

        Assert.Equal(StepStatus.Trapped, trapped.Status);
        Assert.Equal(0, trapped.Clocks);
    }

    [Fact]
    public void Every_undefined_extension_traps_after_its_fetch_cycle()
    {
        var extension = Cdp1804ExtendedRegistry.Create();
        for (var opcode = 0; opcode <= 0xFF; opcode++)
        {
            if (extension.IsDefined((byte)opcode))
            {
                continue;
            }

            var memory = Program(0x68, (byte)opcode);
            var cpu = new Cpu(memory, registry: Cdp1804ExtendedRegistry.CreateFull());
            cpu.Step();
            cpu.Step();
            cpu.Step();

            Assert.Equal((byte)opcode, cpu.State.TrapOpcode);
            Assert.Equal((ushort)1, cpu.State.Trap?.Address);
            Assert.Equal(StepStatus.Trapped, cpu.Step().Status);
        }
    }

    [Fact]
    public void Prefix_pending_survives_snapshot_and_restore()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        memory.Write(1, 0xC3);
        memory.Write(2, 0x12);
        memory.Write(3, 0x34);
        var registry = Cdp1804ExtendedRegistry.CreateFull();
        var cpu = new Cpu(memory, registry: registry);
        cpu.Step();
        cpu.Step();
        var snapshot = cpu.Snapshot();

        var resumed = new Cpu(memory, registry: registry);
        resumed.Restore(snapshot);
        var second = resumed.Step();
        while (resumed.State.Cycle != MachineCycle.S0)
        {
            resumed.Step();
        }

        Assert.True(snapshot.ExtendedPrefixPending);
        Assert.Equal(MachineCycle.S0, second.Cycle);
        Assert.Equal((ushort)0x1234, resumed.State.Registers[3]);
    }

    [Fact]
    public void Rldi_loads_a_sixteen_bit_immediate()
    {
        var memory = Program(0x68, 0xC3, 0x12, 0x34);
        var cpu = Start(memory);

        var cycles = RunInstruction(cpu);

        Assert.Equal(5, cycles);
        Assert.Equal((ushort)0x1234, cpu.State.Registers[3]);
        Assert.Equal((byte)0, cpu.State.TempLow);
    }

    [Fact]
    public void Rlxa_pops_a_register_through_the_x_pointer()
    {
        var memory = Program(0x68, 0x66);
        memory.Write(0x0200, 0x12);
        memory.Write(0x0201, 0x34);
        var cpu = Start(memory);
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0200;

        var cycles = RunInstruction(cpu);

        Assert.Equal(5, cycles);
        Assert.Equal((ushort)0x1234, cpu.State.Registers[6]);
        Assert.Equal((ushort)0x0202, cpu.State.Registers[2]);
    }

    [Fact]
    public void Rsxd_pushes_a_register_and_decrements_the_x_pointer()
    {
        var memory = Program(0x68, 0xA6);
        var cpu = Start(memory);
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0300;
        cpu.State.Registers[6] = 0xABCD;

        var cycles = RunInstruction(cpu);

        Assert.Equal(5, cycles);
        Assert.Equal((byte)0xCD, memory.Read(0x0300));
        Assert.Equal((byte)0xAB, memory.Read(0x02FF));
        Assert.Equal((ushort)0x02FE, cpu.State.Registers[2]);
    }

    [Fact]
    public void Dbnz_long_branches_when_the_register_is_not_zero()
    {
        var memory = Program(0x68, 0x23, 0x03, 0x00);
        var cpu = Start(memory);
        cpu.State.Registers[3] = 2;

        var cycles = RunInstruction(cpu);

        Assert.Equal(5, cycles);
        Assert.Equal((ushort)1, cpu.State.Registers[3]);
        Assert.Equal((ushort)0x0300, cpu.State.Registers[0]);
    }

    [Fact]
    public void Dbnz_skips_the_target_when_the_register_reaches_zero()
    {
        var memory = Program(0x68, 0x23, 0x03, 0x00);
        var cpu = Start(memory);
        cpu.State.Registers[3] = 1;

        var cycles = RunInstruction(cpu);

        Assert.Equal(5, cycles);
        Assert.Equal((ushort)0, cpu.State.Registers[3]);
        Assert.Equal((ushort)4, cpu.State.Registers[0]);
    }

    [Fact]
    public void Rnx_copies_register_n_to_register_x()
    {
        var memory = Program(0x68, 0xB3);
        var cpu = Start(memory);
        cpu.State.X = 5;
        cpu.State.Registers[3] = 0x1234;

        cpu.Step();
        cpu.Step();
        var firstStage = cpu.Step();

        Assert.Equal(MachineCycle.S1, firstStage.Cycle);
        Assert.Equal((ushort)0, cpu.State.Registers[5]);

        var secondStage = cpu.Step();

        Assert.Equal(MachineCycle.S1, secondStage.Cycle);
        Assert.Equal((ushort)0x1234, cpu.State.Registers[5]);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
    }

    [Fact]
    public void Dsav_pushes_t_d_and_the_shifted_data_byte()
    {
        var memory = Program(0x68, 0x76);
        var cpu = Start(memory);
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0300;
        cpu.State.T = 0x11;
        cpu.State.D = 0x22;
        cpu.State.DF = true;

        var cycles = RunInstruction(cpu);

        Assert.Equal(6, cycles);
        Assert.Equal((byte)0x11, memory.Read(0x02FF));
        Assert.Equal((byte)0x22, memory.Read(0x02FE));
        Assert.Equal((byte)0x91, memory.Read(0x02FD));
        Assert.Equal((byte)0x91, cpu.State.D);
        Assert.False(cpu.State.DF);
        Assert.Equal((ushort)0x02FD, cpu.State.Registers[2]);
    }

    [Fact]
    public void Bci_branches_and_clears_the_counter_interrupt_latch()
    {
        var memory = Program(0x68, 0x3E, 0x10);
        var cpu = Start(memory);
        cpu.State.CounterInterrupt = true;
        cpu.State.ToggleQ = true;

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((ushort)0x0010, cpu.State.Registers[0]);
        Assert.False(cpu.State.CounterInterrupt);
        Assert.False(cpu.State.ToggleQ);
    }

    [Fact]
    public void Bci_skips_the_target_without_a_counter_interrupt()
    {
        var memory = Program(0x68, 0x3E, 0x10);
        var cpu = Start(memory);

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((ushort)3, cpu.State.Registers[0]);
    }

    [Fact]
    public void Bxi_branches_on_the_external_interrupt_pin_without_clearing_it()
    {
        var memory = Program(0x68, 0x3F, 0x20);
        var pins = new LinePins { Interrupt = true };
        var cpu = Start(memory, pins);

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((ushort)0x0020, cpu.State.Registers[0]);
        Assert.True(pins.Interrupt);
    }

    [Fact]
    public void Bxi_skips_the_target_when_the_pin_is_released()
    {
        var memory = Program(0x68, 0x3F, 0x20);
        var cpu = Start(memory);

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((ushort)3, cpu.State.Registers[0]);
    }

    [Theory]
    [InlineData(0xF4, 0x99, 0x01, 0x00, true)]
    [InlineData(0xFC, 0x19, 0x01, 0x20, false)]
    [InlineData(0x74, 0x99, 0x01, 0x01, true)]
    [InlineData(0x7C, 0x19, 0x01, 0x21, false)]
    [InlineData(0xF4, 0x61, 0x99, 0x60, true)]
    [InlineData(0xFC, 0x61, 0x99, 0x60, true)]
    [InlineData(0x74, 0x60, 0x99, 0x60, true)]
    [InlineData(0xF4, 0x99, 0x99, 0x98, true)]
    public void Decimal_add_variants_adjust_and_set_df(byte opcode, byte data, byte operand, byte expected, bool carry)
    {
        var memory = Program(0x68, opcode, operand);
        memory.Write(0x0200, operand);
        var cpu = Start(memory);
        cpu.State.D = data;
        cpu.State.DF = opcode is 0x74 or 0x7C;
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0200;

        var cycles = RunInstruction(cpu);

        Assert.Equal(4, cycles);
        Assert.Equal(expected, cpu.State.D);
        Assert.Equal(carry, cpu.State.DF);
    }

    [Theory]
    [InlineData(0xF7, 0x99, 0x88, 0x11, true)]
    [InlineData(0xFF, 0x11, 0x09, 0x02, true)]
    [InlineData(0x77, 0x88, 0x99, 0x88, false)]
    [InlineData(0x7F, 0x11, 0x09, 0x01, true)]
    public void Decimal_subtract_variants_adjust_and_keep_df(byte opcode, byte data, byte operand, byte expected, bool noBorrow)
    {
        var memory = Program(0x68, opcode, operand);
        memory.Write(0x0200, operand);
        var cpu = Start(memory);
        cpu.State.D = data;
        cpu.State.DF = opcode is not (0x77 or 0x7F);
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0200;

        var cycles = RunInstruction(cpu);

        Assert.Equal(4, cycles);
        Assert.Equal(expected, cpu.State.D);
        Assert.Equal(noBorrow, cpu.State.DF);
    }

    [Fact]
    public void Ldc_loads_the_counter_and_holding_register_when_stopped()
    {
        var memory = Program(0x68, 0x06);
        var cpu = Start(memory);
        cpu.State.D = 0x42;
        cpu.State.CounterInterrupt = true;
        cpu.State.ToggleQ = true;

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((byte)0x42, cpu.State.Counter);
        Assert.Equal((byte)0x42, cpu.State.CounterHolding);
        Assert.False(cpu.State.CounterInterrupt);
        Assert.False(cpu.State.ToggleQ);
    }

    [Fact]
    public void Ldc_loads_only_the_holding_register_when_running()
    {
        var memory = Program(0x68, 0x06);
        var cpu = Start(memory);
        cpu.State.D = 0x42;
        cpu.State.Counter = 0x10;
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.State.ToggleQ = true;

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((byte)0x10, cpu.State.Counter);
        Assert.Equal((byte)0x42, cpu.State.CounterHolding);
        Assert.True(cpu.State.CounterInterrupt);
        Assert.True(cpu.State.ToggleQ);
    }

    [Fact]
    public void Gec_reads_the_counter_and_stpc_stops_it()
    {
        var memory = Program(0x68, 0x08, 0x68, 0x00);
        var cpu = Start(memory);
        cpu.State.Counter = 0x5A;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.State.CounterPrescaler = 7;

        var first = RunInstruction(cpu);
        var second = RunInstruction(cpu);

        Assert.Equal(3, first);
        Assert.Equal(3, second);
        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal(CounterTimerMode.Stopped, cpu.State.CounterMode);
        Assert.Equal((byte)0, cpu.State.CounterPrescaler);
    }

    [Fact]
    public void Dtc_decrements_the_counter()
    {
        var memory = Program(0x68, 0x01);
        var cpu = Start(memory);
        cpu.State.Counter = 0x01;

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal((byte)0x00, cpu.State.Counter);
    }

    [Theory]
    [InlineData(0x07, CounterTimerMode.Timer)]
    [InlineData(0x05, CounterTimerMode.Event1)]
    [InlineData(0x03, CounterTimerMode.Event2)]
    [InlineData(0x04, CounterTimerMode.PulseWidth1)]
    [InlineData(0x02, CounterTimerMode.PulseWidth2)]
    public void Counter_mode_instructions_start_the_selected_mode(byte opcode, CounterTimerMode expected)
    {
        var memory = Program(0x68, opcode);
        var cpu = Start(memory);
        cpu.State.CounterPrescaler = 9;

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.Equal(expected, cpu.State.CounterMode);
    }

    [Fact]
    public void Etq_xie_xid_cie_and_cid_control_their_flags()
    {
        var memory = Program(0x68, 0x09, 0x68, 0x0B, 0x68, 0x0A, 0x68, 0x0D, 0x68, 0x0C);
        var cpu = Start(memory);

        RunInstruction(cpu);
        Assert.True(cpu.State.ToggleQ);

        RunInstruction(cpu);
        Assert.False(cpu.State.ExternalInterruptEnable);

        RunInstruction(cpu);
        Assert.True(cpu.State.ExternalInterruptEnable);

        RunInstruction(cpu);
        Assert.False(cpu.State.CounterInterruptEnable);

        RunInstruction(cpu);
        Assert.True(cpu.State.CounterInterruptEnable);
    }

    [Fact]
    public void Cid_disables_the_counter_interrupt_without_clearing_the_latch()
    {
        var memory = Program(0x68, 0x0D);
        var cpu = Start(memory);
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterInterruptEnable = true;

        var cycles = RunInstruction(cpu);

        Assert.Equal(3, cycles);
        Assert.False(cpu.State.CounterInterruptEnable);
        Assert.True(cpu.State.CounterInterrupt);
    }

    [Fact]
    public void Extended_state_survives_snapshot_and_restore()
    {
        var memory = Program(0x68, 0x06);
        var registry = Cdp1804ExtendedRegistry.CreateFull();
        var cpu = Start(memory);
        cpu.State.Counter = 0x12;
        cpu.State.CounterHolding = 0x34;
        cpu.State.CounterPrescaler = 5;
        cpu.State.CounterMode = CounterTimerMode.Event1;
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterInterruptEnable = false;
        cpu.State.ExternalInterruptEnable = false;
        cpu.State.ToggleQ = true;
        cpu.State.TempLow = 0x5A;
        var snapshot = cpu.Snapshot();

        var restored = new Cpu(memory, registry: registry);
        restored.Restore(snapshot);

        Assert.Equal(snapshot.Counter, restored.State.Counter);
        Assert.Equal(snapshot.CounterHolding, restored.State.CounterHolding);
        Assert.Equal(snapshot.CounterPrescaler, restored.State.CounterPrescaler);
        Assert.Equal(snapshot.CounterMode, restored.State.CounterMode);
        Assert.True(restored.State.CounterInterrupt);
        Assert.False(restored.State.CounterInterruptEnable);
        Assert.False(restored.State.ExternalInterruptEnable);
        Assert.True(restored.State.ToggleQ);
        Assert.Equal((byte)0x5A, restored.State.TempLow);
    }

    [Fact]
    public void Reset_clears_extended_state_and_prefix()
    {
        var cpu = Start(Program(0x68, 0x06));
        cpu.State.Counter = 0x12;
        cpu.State.CounterHolding = 0x34;
        cpu.State.CounterMode = CounterTimerMode.Timer;
        cpu.State.CounterInterrupt = true;
        cpu.State.CounterInterruptEnable = false;
        cpu.State.ExternalInterruptEnable = false;
        cpu.State.ToggleQ = true;
        cpu.State.ExtendedPrefixPending = true;

        cpu.Reset();

        Assert.Equal((byte)0x12, cpu.State.Counter);
        Assert.Equal((byte)0x34, cpu.State.CounterHolding);
        Assert.Equal((byte)0, cpu.State.CounterPrescaler);
        Assert.Equal(CounterTimerMode.Stopped, cpu.State.CounterMode);
        Assert.False(cpu.State.CounterInterrupt);
        Assert.True(cpu.State.CounterInterruptEnable);
        Assert.True(cpu.State.ExternalInterruptEnable);
        Assert.False(cpu.State.ToggleQ);
        Assert.False(cpu.State.ExtendedPrefixPending);
    }

    [Fact]
    public void Scal_calls_and_sret_returns_with_the_expected_cycles()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        memory.Write(1, 0x84);
        memory.Write(2, 0x03);
        memory.Write(3, 0x00);
        memory.Write(4, 0xAA);
        memory.Write(0x0300, 0x68);
        memory.Write(0x0301, 0x94);
        var cpu = Start(memory);
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0200;
        cpu.State.Registers[4] = 0xABCD;

        var call = RunInstruction(cpu);

        Assert.Equal(10, call);
        Assert.Equal((ushort)0x0300, cpu.State.Registers[0]);
        Assert.Equal((ushort)0x0004, cpu.State.Registers[4]);
        Assert.Equal((ushort)0x01FE, cpu.State.Registers[2]);
        Assert.Equal((byte)0xCD, memory.Read(0x0200));
        Assert.Equal((byte)0xAB, memory.Read(0x01FF));

        var ret = RunInstruction(cpu);

        Assert.Equal(8, ret);
        Assert.Equal((ushort)0x0004, cpu.State.Registers[0]);
        Assert.Equal((ushort)0xABCD, cpu.State.Registers[4]);
        Assert.Equal((ushort)0x0200, cpu.State.Registers[2]);
    }

    [Fact]
    public void Every_defined_extension_uses_the_matrix_cycle_count()
    {
        var extension = Cdp1804ExtendedRegistry.Create();
        for (var opcode = 0; opcode <= 0xFF; opcode++)
        {
            if (!extension.IsDefined((byte)opcode))
            {
                continue;
            }

            var memory = Program(0x68, (byte)opcode);
            var cpu = Start(memory);

            var cycles = RunInstruction(cpu);

            Assert.Equal(ExpectedCycles((byte)opcode), cycles);
            Assert.Null(cpu.State.Trap);
        }
    }

    private static int ExpectedCycles(byte opcode)
    {
        if (opcode <= 0x0D)
        {
            return 3;
        }

        if ((opcode & 0xF0) == 0x20)
        {
            return 5;
        }

        if (opcode is 0x3E or 0x3F)
        {
            return 3;
        }

        if ((opcode & 0xF0) == 0x60)
        {
            return 5;
        }

        if (opcode == 0x76)
        {
            return 6;
        }

        if ((opcode & 0xF0) == 0x70)
        {
            return 4;
        }

        return (opcode & 0xF0) switch
        {
            0x80 => 10,
            0x90 => 8,
            0xA0 => 5,
            0xB0 => 4,
            0xC0 => 5,
            _ => 4,
        };
    }

    private static CompiledMemoryMap Program(params byte[] bytes)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        for (var index = 0; index < bytes.Length; index++)
        {
            memory.Write((ushort)index, bytes[index]);
        }

        return memory;
    }

    private static Cpu Start(CompiledMemoryMap memory, LinePins? pins = null)
    {
        var cpu = new Cpu(memory, pins: pins, registry: Cdp1804ExtendedRegistry.CreateFull());
        cpu.Step();
        return cpu;
    }

    private static int RunInstruction(Cpu cpu)
    {
        var count = 0;
        var sawS1 = false;
        do
        {
            var result = cpu.Step();
            Assert.Equal(StepStatus.Executed, result.Status);
            count++;
            sawS1 |= result.Cycle == MachineCycle.S1;
        }
        while (!sawS1 || cpu.State.Cycle != MachineCycle.S0);
        return count;
    }
}
