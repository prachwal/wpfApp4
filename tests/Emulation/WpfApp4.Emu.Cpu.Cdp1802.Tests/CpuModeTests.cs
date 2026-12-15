using WpfApp4.Emu.Cpu.Cdp1802;
using CpuSnapshot = WpfApp4.Emu.Cpu.Cdp1802.CpuSnapshot;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>CLEAR/WAIT hardware modes, reset, load and pause.</summary>
public sealed class CpuModeTests
{
    [Theory]
    [InlineData(false, false, CpuMode.Load)]
    [InlineData(false, true, CpuMode.Reset)]
    [InlineData(true, false, CpuMode.Pause)]
    [InlineData(true, true, CpuMode.Run)]
    public void Clear_wait_table_selects_the_hardware_mode(bool clearHigh, bool waitHigh, CpuMode expected)
    {
        var pins = new LinePins { ClearHigh = clearHigh, WaitHigh = waitHigh };

        Assert.Equal(expected, CpuModeResolver.Resolve(pins));
        Assert.Equal(expected, CpuModeResolver.Resolve(clearHigh, waitHigh));
    }

    [Fact]
    public void Held_reset_latches_hardware_values_and_preserves_other_fields()
    {
        var sink = new CountingQOutput();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { ClearHigh = false, WaitHigh = true };
        var cpu = new Cpu(memory, pins: pins, qOutput: sink);
        cpu.State.D = 0x5A;
        cpu.State.DF = true;
        cpu.State.T = 0x99;
        cpu.State.Registers[0] = 0x1111;
        cpu.State.Registers[1] = 0x2222;
        cpu.State.X = 3;
        cpu.State.P = 2;
        cpu.State.I = true;
        cpu.State.N = true;
        cpu.State.Q = true;

        var result = cpu.Step();

        Assert.Equal(StepStatus.Reset, result.Status);
        Assert.Equal(0, result.Clocks);
        Assert.Equal(0, cpu.State.TotalClocks);
        Assert.Equal(CpuMode.Reset, cpu.State.Mode);
        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
        Assert.True(cpu.State.IE);
        Assert.False(cpu.State.I);
        Assert.False(cpu.State.N);
        Assert.False(cpu.State.Q);
        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.True(cpu.State.DF);
        Assert.Equal((byte)0x99, cpu.State.T);
        Assert.Equal((ushort)0x1111, cpu.State.Registers[0]);
        Assert.Equal((ushort)0x2222, cpu.State.Registers[1]);
        Assert.Equal((byte)3, cpu.State.X);
        Assert.Equal((byte)2, cpu.State.P);
        Assert.Equal(1, sink.Count);
        Assert.False(sink.Last);

        var repeated = cpu.Step();

        Assert.Equal(StepStatus.Reset, repeated.Status);
        Assert.Equal(0, cpu.State.TotalClocks);
        Assert.Equal(1, sink.Count);
    }

    [Fact]
    public void Releasing_reset_runs_init_with_the_hardware_profile_and_starts_the_program()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        memory.Write(2, 0x00);
        var pins = new LinePins { ClearHigh = false, WaitHigh = true };
        var cpu = new Cpu(memory, pins: pins);
        cpu.State.Registers[0] = 0x1111;
        cpu.State.Registers[1] = 0x2222;
        cpu.State.X = 3;
        cpu.State.P = 2;
        cpu.Step();

        pins.ClearHigh = true;
        var init = cpu.Step();

        Assert.Equal(MachineCycle.Init, init.Cycle);
        Assert.Equal(9, init.Clocks);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
        Assert.Equal(CpuMode.Run, cpu.State.Mode);
        Assert.Equal((byte)0, cpu.State.X);
        Assert.Equal((byte)0, cpu.State.P);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
        Assert.Equal((ushort)0x2222, cpu.State.Registers[1]);

        var fetch = cpu.Step();
        var execute = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal(MachineCycle.S1, execute.Cycle);
        Assert.Equal((byte)0x42, cpu.State.D);
    }

    [Fact]
    public void Compatibility_profile_uses_an_eight_clock_init()
    {
        var pins = new LinePins { ClearHigh = false, WaitHigh = true };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), profile: Cdp1802Profile.MameCompatibility, pins: pins);
        cpu.Step();
        pins.ClearHigh = true;

        var init = cpu.Step();

        Assert.Equal(MachineCycle.Init, init.Cycle);
        Assert.Equal(8, init.Clocks);
    }

    [Fact]
    public void Init_accepts_neither_dma_nor_interrupts()
    {
        var dma = new SequenceDmaBus(0x5A);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins
        {
            ClearHigh = false,
            WaitHigh = true,
            Interrupt = true,
            DmaIn = true,
        };
        var cpu = new Cpu(memory, pins: pins, dma: dma);

        cpu.Step();
        Assert.True(cpu.State.IE);

        pins.ClearHigh = true;
        var init = cpu.Step();

        Assert.Equal(MachineCycle.Init, init.Cycle);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
        Assert.NotEqual(MachineCycle.S3, cpu.State.Cycle);
        Assert.Equal(DmaDirection.None, cpu.State.Dma);
        Assert.Equal(0, dma.ReadCount);
    }

    [Fact]
    public void Reset_cancels_an_accepted_dma_cycle()
    {
        var dma = new SequenceDmaBus(0x5A);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        var accepted = cpu.Step();

        Assert.Equal(MachineCycle.S1, accepted.Cycle);
        Assert.Equal(MachineCycle.S2, cpu.State.Cycle);
        Assert.Equal(DmaDirection.In, cpu.State.Dma);

        pins.ClearHigh = false;
        pins.WaitHigh = true;
        var reset = cpu.Step();

        Assert.Equal(StepStatus.Reset, reset.Status);
        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
        Assert.Equal(DmaDirection.None, cpu.State.Dma);
        Assert.False(cpu.State.IsIdle);
        Assert.Equal(0, dma.ReadCount);

        pins.ClearHigh = true;
        var init = cpu.Step();

        Assert.Equal(MachineCycle.Init, init.Cycle);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
    }

    [Fact]
    public void Pause_stops_without_clocks_and_resumes_the_same_stage()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        var pins = new LinePins();
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        var fetch = cpu.Step();

        pins.WaitHigh = false;
        var paused = cpu.Step();
        var repeated = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal(StepStatus.Paused, paused.Status);
        Assert.Equal(0, paused.Clocks);
        Assert.Equal(StepStatus.Paused, repeated.Status);
        Assert.Equal(MachineCycle.S1, cpu.State.Cycle);
        Assert.Equal(17, cpu.State.TotalClocks);

        pins.WaitHigh = true;
        var resumed = cpu.Step();

        Assert.Equal(MachineCycle.S1, resumed.Cycle);
        Assert.Equal(8, resumed.Clocks);
        Assert.Equal((byte)0x42, cpu.State.D);
    }

    [Fact]
    public void Pause_defers_an_accepted_dma_cycle_until_resume()
    {
        var dma = new SequenceDmaBus(0x5A);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        pins.WaitHigh = false;
        var paused = cpu.Step();

        Assert.Equal(StepStatus.Paused, paused.Status);
        Assert.Equal(DmaDirection.In, cpu.State.Dma);
        Assert.Equal(MachineCycle.S2, cpu.State.Cycle);

        pins.WaitHigh = true;
        var dmaCycle = cpu.Step();

        Assert.Equal(MachineCycle.S2, dmaCycle.Cycle);
        Assert.Equal((byte)0x5A, memory.Read(0x0300));
        Assert.Equal((ushort)0x0301, cpu.State.Registers[0]);
    }

    [Fact]
    public void Load_writes_dma_input_to_memory_and_stays_in_load_mode()
    {
        var dma = new SequenceDmaBus(0xAA, 0xBB);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.State.Registers[0] = 0x0300;

        var first = cpu.Step();
        var second = cpu.Step();

        Assert.Equal(StepStatus.Executed, first.Status);
        Assert.Equal(MachineCycle.Load, first.Cycle);
        Assert.Equal(8, first.Clocks);
        Assert.Equal(MachineCycle.Load, second.Cycle);
        Assert.Equal(CpuMode.Load, cpu.State.Mode);
        Assert.Equal(MachineCycle.Load, cpu.State.Cycle);
        Assert.Equal((byte)0xAA, memory.Read(0x0300));
        Assert.Equal((byte)0xBB, memory.Read(0x0301));
        Assert.Equal((ushort)0x0302, cpu.State.Registers[0]);
        Assert.Null(cpu.State.Trap);
        Assert.Equal(16, cpu.State.TotalClocks);
    }

    [Fact]
    public void Load_requires_a_dma_bus()
    {
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        Assert.Throws<InvalidOperationException>(() => new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins));
    }

    [Fact]
    public void Load_is_visible_in_the_trace_with_device_and_memory_transfers()
    {
        var dma = new SequenceDmaBus(0x66);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware, dma: dma);
        var cpu = new Cpu(observer, pins: pins, dma: observer, observer: observer);
        cpu.State.Registers[0] = 0x0300;

        cpu.Step();

        var entry = observer.Capture().Entries.ToArray()[^1];
        Assert.Equal(MachineCycle.Load, entry.Cycle);
        var transfers = entry.Transfers.ToArray();
        Assert.Equal(TraceTransferKind.DmaIn, transfers[0].Kind);
        Assert.Equal(TraceTransferKind.Write, transfers[1].Kind);
        Assert.Equal((ushort)0x0300, transfers[1].Address);
    }

    [Fact]
    public void Leaving_load_mode_returns_to_instruction_fetch()
    {
        var dma = new SequenceDmaBus(0xAA);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();

        pins.ClearHigh = true;
        pins.WaitHigh = true;
        var fetch = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal(MachineCycle.S1, cpu.State.Cycle);
        Assert.Equal(CpuMode.Run, cpu.State.Mode);
    }

    [Fact]
    public void Snapshot_restore_preserves_the_latched_mode()
    {
        var dma = new SequenceDmaBus(0xAA, 0xBB);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        var snapshot = cpu.Snapshot();

        var resumed = new Cpu(memory, pins: pins, dma: dma);
        resumed.Restore(snapshot);

        Assert.Equal(CpuMode.Load, snapshot.Mode);
        Assert.Equal(CpuMode.Load, resumed.State.Mode);
        Assert.Equal(MachineCycle.Load, resumed.State.Cycle);

        var next = resumed.Step();
        Assert.Equal((byte)0xBB, memory.Read(1));
        Assert.Equal(MachineCycle.Load, next.Cycle);
    }

    [Fact]
    public void Run_returns_the_held_mode_status_without_consuming_clocks()
    {
        var paused = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: new LinePins { WaitHigh = false });
        var reset = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: new LinePins { ClearHigh = false, WaitHigh = true });

        var pausedResult = paused.Run(100);
        var resetResult = reset.Run(100);
        var pausedWithoutBudget = paused.Run(0);
        var resetWithoutBudget = reset.Run(0);

        Assert.Equal(StepStatus.Paused, pausedResult.Status);
        Assert.Equal(0, pausedResult.Clocks);
        Assert.Equal(StepStatus.Reset, resetResult.Status);
        Assert.Equal(0, resetResult.Clocks);
        Assert.Equal(StepStatus.Paused, pausedWithoutBudget.Status);
        Assert.Equal(StepStatus.Reset, resetWithoutBudget.Status);
    }

    [Fact]
    public void Run_budget_accounts_for_load_cycles()
    {
        var dma = new SequenceDmaBus(0xAA, 0xBB);
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins, dma: dma);

        var result = cpu.Run(8);

        Assert.Equal(StepStatus.BudgetExhausted, result.Status);
        Assert.Equal(8, result.Clocks);
        Assert.Equal(1, dma.ReadCount);
    }

    [Fact]
    public void Programmatic_reset_enables_interrupts_and_keeps_data_fields()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var cpu = new Cpu(memory);
        cpu.State.D = 0x5A;
        cpu.State.DF = true;
        cpu.State.T = 0x11;
        cpu.State.Registers[0] = 0x1234;
        cpu.State.Registers[1] = 0x5678;
        cpu.State.X = 3;
        cpu.State.P = 2;
        cpu.State.I = true;
        cpu.State.N = true;
        cpu.State.Q = true;

        cpu.Reset();

        Assert.True(cpu.State.IE);
        Assert.False(cpu.State.I);
        Assert.False(cpu.State.N);
        Assert.False(cpu.State.Q);
        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.True(cpu.State.DF);
        Assert.Equal((byte)0x11, cpu.State.T);
        Assert.Equal((ushort)0x1234, cpu.State.Registers[0]);
        Assert.Equal((ushort)0x5678, cpu.State.Registers[1]);
        Assert.Equal((byte)3, cpu.State.X);
        Assert.Equal((byte)2, cpu.State.P);
        Assert.Equal(MachineCycle.Init, cpu.State.Cycle);
    }

    [Fact]
    public void Initial_state_copy_keeps_the_latched_mode()
    {
        var state = new CpuState { Mode = CpuMode.Pause };
        var pins = new LinePins { WaitHigh = false };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), state, pins: pins);

        Assert.Equal(CpuMode.Pause, cpu.State.Mode);
    }

    [Fact]
    public void Mode_property_reads_the_current_pin_levels()
    {
        var pins = new LinePins();
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins);
        Assert.Equal(CpuMode.Run, cpu.Mode);

        pins.ClearHigh = false;
        Assert.Equal(CpuMode.Reset, cpu.Mode);

        pins.WaitHigh = false;
        Assert.Equal(CpuMode.Load, cpu.Mode);

        pins.ClearHigh = true;
        Assert.Equal(CpuMode.Pause, cpu.Mode);
    }

    [Fact]
    public void Load_wraps_r0_after_the_last_address()
    {
        var dma = new SequenceDmaBus(0x5A);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.State.Registers[0] = 0xFFFF;

        cpu.Step();

        Assert.Equal((byte)0x5A, memory.Read(0xFFFF));
        Assert.Equal((ushort)0x0000, cpu.State.Registers[0]);
    }

    [Fact]
    public void Held_reset_does_not_record_a_machine_cycle()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { ClearHigh = false, WaitHigh = true };
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, pins: pins, observer: observer);

        cpu.Step();
        cpu.Step();

        Assert.Empty(observer.Capture().Entries.ToArray());
        Assert.Equal(0, observer.Clocks);
    }

    [Fact]
    public void Restore_rejects_an_undefined_mode()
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
            valid.P,
            valid.X,
            valid.IE,
            valid.I,
            valid.N,
            valid.Q,
            valid.T,
            valid.Cycle,
            valid.NextCycle,
            (CpuMode)0x7F,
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
    public void Held_reset_clears_a_pending_trap_and_allows_init()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var pins = new LinePins();
        var cpu = new Cpu(memory, pins: pins);
        cpu.Run(100);
        Assert.Equal((byte)0x68, cpu.State.TrapOpcode);

        pins.ClearHigh = false;
        pins.WaitHigh = true;
        var reset = cpu.Step();

        Assert.Equal(StepStatus.Reset, reset.Status);
        Assert.Null(cpu.State.TrapOpcode);

        pins.ClearHigh = true;
        var init = cpu.Step();

        Assert.Equal(MachineCycle.Init, init.Cycle);
        Assert.Equal(9, init.Clocks);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
    }

    [Fact]
    public void Load_clears_a_pending_trap_from_the_previous_program()
    {
        var dma = new SequenceDmaBus(0xAA);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var pins = new LinePins();
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Run(100);
        Assert.NotNull(cpu.State.Trap);

        pins.ClearHigh = false;
        pins.WaitHigh = false;
        var load = cpu.Step();

        Assert.Equal(MachineCycle.Load, load.Cycle);
        Assert.Null(cpu.State.Trap);

        pins.ClearHigh = true;
        pins.WaitHigh = true;
        var fetch = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal(StepStatus.Executed, fetch.Status);
    }

    [Fact]
    public void Pause_preserves_a_nonzero_instruction_stage_and_temp_high()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x00);
        var pins = new LinePins();
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.P = 1;
        cpu.State.Registers[1] = 0x0200;
        cpu.Step();
        var firstStage = cpu.Step();

        Assert.Equal(MachineCycle.S1, firstStage.Cycle);
        Assert.Equal((byte)1, cpu.State.Stage);
        Assert.Equal((byte)0x03, cpu.State.TempHigh);

        pins.WaitHigh = false;
        var paused = cpu.Step();

        Assert.Equal(StepStatus.Paused, paused.Status);
        Assert.Equal((byte)1, cpu.State.Stage);
        Assert.Equal((byte)0x03, cpu.State.TempHigh);
        Assert.Equal(MachineCycle.S1, cpu.State.Cycle);

        pins.WaitHigh = true;
        var resumed = cpu.Step();

        Assert.Equal(MachineCycle.S1, resumed.Cycle);
        Assert.Equal((ushort)0x0300, cpu.State.Registers[1]);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
    }

    [Fact]
    public void Programmatic_reset_latches_the_mode_from_the_current_pins()
    {
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins, dma: new SequenceDmaBus(0));

        cpu.Reset();

        Assert.Equal(CpuMode.Load, cpu.State.Mode);

        pins.ClearHigh = true;
        pins.WaitHigh = true;
        cpu.Reset();

        Assert.Equal(CpuMode.Run, cpu.State.Mode);
    }

    [Fact]
    public void Held_reset_clears_the_reported_opcode()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        var pins = new LinePins();
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.Step();
        Assert.Equal((byte)0xF8, cpu.State.Opcode);

        pins.ClearHigh = false;
        pins.WaitHigh = true;
        var reset = cpu.Step();

        Assert.Equal((byte)0, reset.Opcode);
        Assert.Equal((byte)0, cpu.State.Opcode);
        Assert.Equal((byte)0, cpu.State.ExtendedOpcode);
    }

    [Fact]
    public void Restore_rearms_the_paused_notification()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { WaitHigh = false };
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, pins: pins, observer: observer);
        cpu.Step();
        Assert.Single(observer.Capture().Entries.ToArray());
        var snapshot = cpu.Snapshot();

        cpu.Restore(snapshot);
        cpu.Step();

        var entries = observer.Capture().Entries.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(StepStatus.Paused, entries[1].Status);
    }

    private sealed class CountingQOutput : IQOutput
    {
        public int Count { get; private set; }

        public bool Last { get; private set; }

        public void OnQChanged(bool value)
        {
            Count++;
            Last = value;
        }
    }

    private sealed class SequenceDmaBus : IDmaBus
    {
        private readonly Queue<byte> values;

        public SequenceDmaBus(params byte[] values) => this.values = new Queue<byte>(values);

        public int ReadCount { get; private set; }

        public byte ReadInput()
        {
            ReadCount++;
            return values.Dequeue();
        }

        public void WriteOutput(byte value)
        {
        }
    }
}
