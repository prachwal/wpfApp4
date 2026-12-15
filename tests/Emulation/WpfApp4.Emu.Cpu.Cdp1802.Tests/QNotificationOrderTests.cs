using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Pins that Q notifications are delivered after the CPU state already holds the new value.</summary>
public sealed class QNotificationOrderTests
{
    [Fact]
    public void Reset_notifies_after_state_q_is_cleared()
    {
        var sink = new StateProbe();
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), new CpuState { Q = true }, qOutput: sink);
        sink.Cpu = cpu;

        cpu.Reset();

        Assert.Equal(1, sink.Count);
        Assert.False(sink.ValueSeenInState);
        Assert.False(sink.Notified);
    }

    [Fact]
    public void Restore_notifies_after_state_q_is_applied()
    {
        var source = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), new CpuState { Q = true });
        var snapshot = source.Snapshot();
        var sink = new StateProbe();
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), qOutput: sink);
        sink.Cpu = cpu;

        cpu.Restore(snapshot);

        Assert.Equal(1, sink.Count);
        Assert.True(sink.ValueSeenInState);
        Assert.True(sink.Notified);
    }

    private sealed class StateProbe : IQOutput
    {
        public Cpu? Cpu { get; set; }

        public int Count { get; private set; }

        public bool ValueSeenInState { get; private set; }

        public bool Notified { get; private set; }

        public void OnQChanged(bool value)
        {
            Count++;
            Notified = value;
            ValueSeenInState = Cpu!.State.Q;
        }
    }
}
