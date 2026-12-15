using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>DMA cycles, interrupt entry and request arbitration.</summary>
public sealed class InterruptDmaComponentTests
{
    [Fact]
    public void Dma_input_writes_the_device_byte_and_increments_r0()
    {
        var dma = new TestDmaBus { Input = 0x5A };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        var result = cpu.Step();

        Assert.Equal(MachineCycle.S2, result.Cycle);
        Assert.Equal(8, result.Clocks);
        Assert.Equal((byte)0x5A, memory.Read(0x0300));
        Assert.Equal((ushort)0x0301, cpu.State.Registers[0]);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
        Assert.Equal(DmaDirection.None, cpu.State.Dma);
    }

    [Fact]
    public void Dma_output_passes_memory_to_the_device()
    {
        var dma = new TestDmaBus();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        memory.Write(0x0300, 0x77);
        var pins = new LinePins { DmaOut = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        cpu.Step();

        Assert.Equal((byte)0x77, dma.Output);
        Assert.Equal(1, dma.OutputCount);
        Assert.Equal((ushort)0x0301, cpu.State.Registers[0]);
    }

    [Fact]
    public void Dma_input_wins_over_output_and_interrupt()
    {
        var dma = new TestDmaBus { Input = 0x11 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true, DmaOut = true, Interrupt = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;
        cpu.Step();

        Assert.Equal(0, dma.OutputCount);
        Assert.Equal((byte)0x11, memory.Read(0x0300));
        Assert.Equal((byte)0, cpu.State.T);
    }

    [Fact]
    public void Interrupt_enters_s3_and_switches_context()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        memory.Write(0x0300, 0x00);
        var pins = new LinePins { Interrupt = true };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.P = 3;
        cpu.State.X = 5;
        cpu.State.Registers[3] = 0x0300;
        cpu.State.Registers[1] = 0x0300;
        cpu.State.IE = true;

        cpu.Step();
        cpu.Step();
        var result = cpu.Step();

        Assert.Equal(MachineCycle.S3, result.Cycle);
        Assert.Equal(8, result.Clocks);
        Assert.Equal((byte)0x53, cpu.State.T);
        Assert.Equal((byte)2, cpu.State.X);
        Assert.Equal((byte)1, cpu.State.P);
        Assert.False(cpu.State.IE);
        Assert.Equal((ushort)0x0300, cpu.State.Registers[1]);

        cpu.Step();
        Assert.Equal((ushort)0x0301, cpu.State.Registers[1]);
    }

    [Fact]
    public void Interrupt_is_ignored_when_ie_is_clear()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { Interrupt = true };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.IE = false;

        cpu.Step();
        var result = cpu.Step();

        Assert.Equal(MachineCycle.S1, result.Cycle);
        Assert.False(cpu.State.IE);
        Assert.True(cpu.State.IsIdle);
    }

    [Fact]
    public void Forced_continuation_defers_dma_until_the_instruction_ends()
    {
        var dma = new TestDmaBus { Input = 0x44 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.State.P = 1;
        cpu.State.Registers[1] = 0x0200;

        var fetch = cpu.Step();
        var stage0 = cpu.Step();
        var stage1 = cpu.Step();
        cpu.State.Registers[0] = 0x0300;
        var dmaCycle = cpu.Step();

        Assert.Equal(MachineCycle.S0, fetch.Cycle);
        Assert.Equal(MachineCycle.S1, stage0.Cycle);
        Assert.Equal(MachineCycle.S1, stage1.Cycle);
        Assert.Equal(MachineCycle.S2, dmaCycle.Cycle);
        Assert.Equal((byte)0x44, memory.Read(0x0300));
    }

    [Fact]
    public void Idle_exits_after_a_request_is_accepted()
    {
        var dma = new TestDmaBus { Input = 0x01 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.False(cpu.State.IsIdle);
        Assert.Equal(MachineCycle.S2, cpu.State.Cycle);
    }

    [Fact]
    public void Interrupt_after_ret_can_be_accepted_again()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { Interrupt = true };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.False(cpu.State.IE);
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        var acceptedAgain = cpu.Step();

        Assert.Equal(MachineCycle.S3, acceptedAgain.Cycle);
    }

    [Fact]
    public void Repeated_dma_transfers_keep_incrementing_r0()
    {
        var dma = new TestDmaBus { Input = 0x31 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var recorder = new RecordingBus(memory);
        var cpu = new Cpu(recorder, pins: pins, dma: dma);
        cpu.Step();
        cpu.Run(48);

        Assert.Equal(2, recorder.Writes.Count);
        Assert.All(recorder.Writes, write => Assert.Equal((byte)0x31, write.Value));
    }

    [Fact]
    public void Dma_cycle_is_visible_in_the_trace()
    {
        var dma = new TestDmaBus { Input = 0x66 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var observer = new WpfApp4.Emu.Cpu.Cdp1802.Trace.CycleTraceObserver(
            memory,
            Cdp1802Profile.Hardware,
            dma: dma);
        var cpu = new Cpu(observer, pins: pins, dma: observer, observer: observer);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        cpu.Step();

        var entries = observer.Capture().Entries.ToArray();
        var s2 = entries[^1];
        Assert.Equal(MachineCycle.S2, s2.Cycle);
        var transfers = s2.Transfers.ToArray();
        Assert.Contains(transfers, transfer => transfer.Kind == WpfApp4.Emu.Cpu.Cdp1802.Trace.TraceTransferKind.DmaIn);
        Assert.Contains(transfers, transfer => transfer.Kind == WpfApp4.Emu.Cpu.Cdp1802.Trace.TraceTransferKind.Write);
    }

    [Fact]
    public void Dma_increments_r0_with_wraparound()
    {
        var dma = new TestDmaBus { Input = 0x01 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0xFFFF;

        cpu.Step();

        Assert.Equal((ushort)0x0000, cpu.State.Registers[0]);
    }

    [Fact]
    public void Dma_direction_is_latched_at_acceptance()
    {
        var dma = new TestDmaBus { Input = 0x22 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;
        pins.DmaIn = false;

        cpu.Step();

        Assert.Equal((byte)0x22, memory.Read(0x0300));
        Assert.Equal(DmaDirection.None, cpu.State.Dma);
    }

    [Fact]
    public void Dma_snapshot_round_trips_the_accepted_direction()
    {
        var dma = new TestDmaBus { Input = 0x33 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = new Cpu(memory, pins: pins, dma: dma);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;
        var snapshot = cpu.Snapshot();

        var resumed = new Cpu(memory, pins: pins, dma: dma);
        resumed.Restore(snapshot);

        Assert.Equal(DmaDirection.In, snapshot.Dma);
        Assert.Equal(DmaDirection.In, resumed.State.Dma);
        Assert.Equal(MachineCycle.S2, resumed.State.Cycle);
    }

    [Fact]
    public void Initial_state_copy_keeps_the_accepted_direction()
    {
        var dma = new TestDmaBus { Input = 0x44 };
        var state = new CpuState
        {
            Cycle = MachineCycle.S2,
            NextCycle = MachineCycle.S0,
            Dma = DmaDirection.In,
        };
        state.Registers[0] = 0x0300;
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), state, dma: dma);

        cpu.Step();

        Assert.Equal(DmaDirection.None, cpu.State.Dma);
    }

    [Fact]
    public void Dma_output_is_recorded_in_the_trace()
    {
        var dma = new TestDmaBus();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaOut = true };
        var observer = new WpfApp4.Emu.Cpu.Cdp1802.Trace.CycleTraceObserver(
            memory,
            Cdp1802Profile.Hardware,
            dma: dma);
        var cpu = new Cpu(observer, pins: pins, dma: observer, observer: observer);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        cpu.Step();

        var transfers = observer.Capture().Entries.ToArray()[^1].Transfers.ToArray();
        Assert.Equal(WpfApp4.Emu.Cpu.Cdp1802.Trace.TraceTransferKind.Read, transfers[0].Kind);
        Assert.Equal(WpfApp4.Emu.Cpu.Cdp1802.Trace.TraceTransferKind.DmaOut, transfers[1].Kind);
    }

    [Fact]
    public void Dma_cycle_orders_device_transfer_before_memory_write()
    {
        var dma = new TestDmaBus { Input = 0x55 };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var observer = new WpfApp4.Emu.Cpu.Cdp1802.Trace.CycleTraceObserver(
            memory,
            Cdp1802Profile.Hardware,
            dma: dma);
        var cpu = new Cpu(observer, pins: pins, dma: observer, observer: observer);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        cpu.Step();

        var transfers = observer.Capture().Entries.ToArray()[^1].Transfers.ToArray();
        Assert.Equal(WpfApp4.Emu.Cpu.Cdp1802.Trace.TraceTransferKind.DmaIn, transfers[0].Kind);
        Assert.Equal(WpfApp4.Emu.Cpu.Cdp1802.Trace.TraceTransferKind.Write, transfers[1].Kind);
    }

    [Fact]
    public void Held_interrupt_is_not_accepted_while_ie_is_clear()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { Interrupt = true };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.IE = true;
        cpu.Step();
        cpu.Step();
        cpu.Step();

        var again = cpu.Step();
        var next = cpu.Step();

        Assert.Equal(MachineCycle.S0, again.Cycle);
        Assert.Equal(MachineCycle.S1, next.Cycle);
        Assert.True(cpu.State.IsIdle);
    }

    [Fact]
    public void Ret_re_enables_interrupts_and_allows_another_request()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        memory.Write(0x0300, 0x70);
        memory.Write(0x0400, 0x03);
        var pins = new LinePins { Interrupt = true };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.IE = true;
        cpu.State.Registers[1] = 0x0300;
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0400;

        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.True(cpu.State.IE);
        var acceptedAgain = cpu.Step();

        Assert.Equal(MachineCycle.S3, acceptedAgain.Cycle);
    }

    private sealed class RecordingBus : IBus
    {
        private readonly IBus inner;

        public RecordingBus(IBus inner) => this.inner = inner;

        public List<(ushort Address, byte Value)> Writes { get; } = [];

        public byte Read(uint address) => inner.Read(address);

        public void Write(uint address, byte value)
        {
            Writes.Add((unchecked((ushort)address), value));
            inner.Write(address, value);
        }
    }

    private sealed class TestDmaBus : IDmaBus
    {
        public byte Input { get; set; }

        public byte Output { get; private set; }

        public int OutputCount { get; private set; }

        public byte ReadInput() => Input;

        public void WriteOutput(byte value)
        {
            Output = value;
            OutputCount++;
        }
    }
}
