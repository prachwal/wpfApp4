using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Tests for one-cycle scheduling, signalling and the clock budget.</summary>
public sealed class CycleSchedulerTests
{
    [Fact]
    public void Init_cycle_zeroes_pointers_and_costs_profile_clocks()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var state = new CpuState();
        state.Registers[0] = 0x1234;
        state.P = 3;
        state.X = 7;
        var cpu = new Cpu(memory, state);

        var result = cpu.Step();

        Assert.Equal(MachineCycle.Init, result.Cycle);
        Assert.Equal(9, result.Clocks);
        Assert.Equal((byte)0, cpu.State.P);
        Assert.Equal((byte)0, cpu.State.X);
        Assert.Equal((ushort)0, cpu.State.Registers[0]);
        Assert.Equal(MachineCycle.S0, cpu.State.Cycle);
    }

    [Fact]
    public void One_step_commits_exactly_one_cycle_and_notifies_the_observer()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var observer = new CountingObserver();
        var cpu = new Cpu(memory, observer: observer);
        cpu.Step();

        cpu.Step();

        Assert.Equal(2, observer.Started);
        Assert.Equal(2, observer.Ended);
        Assert.Equal(MachineCycle.S0, observer.LastCycle);
    }

    [Fact]
    public void Paused_pins_stop_the_step_without_consuming_clocks()
    {
        var pins = new LinePins { WaitHigh = false };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins);

        var result = cpu.Step();

        Assert.Equal(StepStatus.Paused, result.Status);
        Assert.Equal(0, result.Clocks);
        Assert.Equal(0, cpu.State.TotalClocks);
    }

    [Fact]
    public void Reentrant_step_from_the_observer_is_rejected()
    {
        Cpu? target = null;
        var observer = new ReentrantObserver(() => target!.Step());
        target = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), observer: observer);

        Assert.Throws<InvalidOperationException>(() => target.Step());
    }

    private sealed class ReentrantObserver : ICycleObserver
    {
        private readonly Action callback;

        public ReentrantObserver(Action callback) => this.callback = callback;

        public void OnCycleStart(in CycleContext context) => callback();

        public void OnCycleEnd(in StepResult result)
        {
        }
    }

    private sealed class CountingObserver : ICycleObserver
    {
        public int Started { get; private set; }

        public int Ended { get; private set; }

        public MachineCycle LastCycle { get; private set; }

        public void OnCycleStart(in CycleContext context) => Started++;

        public void OnCycleEnd(in StepResult result)
        {
            Ended++;
            LastCycle = result.Cycle;
        }
    }
}
