using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Cycle-trace observer tests.</summary>
public sealed class CycleTraceTests
{
    [Fact]
    public void Observer_records_transfers_and_clock_progression()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x7F);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);

        cpu.Step();
        cpu.Step();
        cpu.Step();

        var trace = observer.Capture();
        Assert.Equal(3, trace.Entries.Length);
        Assert.Equal(25, trace.Clocks);
        Assert.Single(trace.Entries.Span[1].Transfers.ToArray());
        Assert.Equal(TraceTransferKind.Read, trace.Entries.Span[1].Transfers.Span[0].Kind);
        Assert.Equal((byte)0xF8, trace.Entries.Span[1].Transfers.Span[0].Value);
        Assert.Equal((byte)0x7F, trace.Entries.Span[2].Transfers.Span[0].Value);
        Assert.Equal(0, observer.DiscardedTransfers);
    }

    [Fact]
    public void Trap_is_recorded_with_its_status()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);

        cpu.Step();
        cpu.Step();
        cpu.Step();
        var entries = observer.Capture().Entries.ToArray();

        Assert.Equal(3, entries.Length);
        Assert.Equal(StepStatus.Executed, entries[1].Status);
        Assert.Equal(StepStatus.Trapped, entries[2].Status);
        Assert.Equal((byte)0x68, entries[2].Opcode);
        Assert.Equal(entries[1].ClocksAfter, entries[2].ClocksAfter);
        Assert.Empty(entries[2].Transfers.ToArray());
        Assert.Equal(StepStatus.Trapped, cpu.Step().Status);
        Assert.Equal(3, observer.Count);
    }

    [Fact]
    public void Run_records_the_trapped_cycle()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);

        var result = cpu.Run(100);

        var entries = observer.Capture().Entries.ToArray();
        Assert.Equal(StepStatus.Trapped, result.Status);
        Assert.Equal(StepStatus.Trapped, entries[^1].Status);
        Assert.Equal(3, entries.Length);
    }

    [Fact]
    public void Pause_is_recorded_once_per_transition()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var pins = new LinePins { WaitHigh = false };
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, pins: pins, observer: observer);

        cpu.Step();
        cpu.Step();
        pins.WaitHigh = true;
        cpu.Step();

        var entries = observer.Capture().Entries.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(StepStatus.Paused, entries[0].Status);
        Assert.Equal(StepStatus.Executed, entries[1].Status);
    }

    [Fact]
    public void Transfers_outside_a_cycle_are_counted_not_recorded()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);

        observer.Write(0x0010, 0xAA);

        Assert.Equal(1, observer.DiscardedTransfers);
        Assert.Empty(observer.Capture().Entries.ToArray());
        Assert.Equal((byte)0xAA, memory.Read(0x0010));
    }
}
