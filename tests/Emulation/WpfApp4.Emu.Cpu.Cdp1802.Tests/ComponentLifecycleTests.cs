using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Lifecycle tests for the default components and the builder wiring.</summary>
public sealed class ComponentLifecycleTests
{
    [Fact]
    public void Attach_twice_is_rejected_by_every_component()
    {
        var host = new CpuHost(new MemoryMapBuilder().Ram(0, 0x10000).Build());
        var components = new ICpuComponent[]
        {
            new FetchDecodeComponent(),
            new MemoryAccessComponent(),
            new ControlFlowComponent(),
            new AluComponent(),
            new IoComponent(),
            new TimingComponent(),
        };

        foreach (var component in components)
        {
            component.Attach(host);
            Assert.Throws<InvalidOperationException>(() => component.Attach(host));
            component.Reset();
            component.OnSignal(CpuSignal.Reset);
        }
    }

    [Fact]
    public void Host_creates_and_attaches_its_transfer_services()
    {
        var host = new CpuHost(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        Assert.Same(host, host.MemoryAccess.Host);
        Assert.Same(host, host.ControlFlow.Host);
        Assert.Same(host, host.Alu.Host);
        Assert.Same(host, host.Io.Host);
    }

    [Fact]
    public void Builder_observer_receives_the_cycle_trace()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var trace = new List<MachineCycle>();
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .WithObserver(new TraceObserver(trace))
            .Build();

        cpu.Run(100);

        Assert.Equal(MachineCycle.Init, trace[0]);
        Assert.Equal(MachineCycle.S0, trace[1]);
        Assert.Contains(MachineCycle.S1, trace);
    }

    [Fact]
    public void Direct_constructor_copies_the_initial_state()
    {
        var state = new CpuState();
        state.Registers[1] = 0x0100;
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), state);

        state.Registers[1] = 0x9999;

        Assert.Equal((ushort)0x0100, cpu.State.Registers[1]);
        Assert.NotSame(state, cpu.State);
    }

    [Fact]
    public void Profile_identity_includes_the_init_duration()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var snapshot = new Cpu(memory).Snapshot();
        var sameNameDifferentTiming = new Cdp1802Profile("cdp1802-hardware", 8);
        var other = new Cpu(memory, profile: sameNameDifferentTiming);

        Assert.Throws<ArgumentException>(() => other.Restore(snapshot));
    }

    private sealed class TraceObserver : ICycleObserver
    {
        private readonly List<MachineCycle> trace;

        public TraceObserver(List<MachineCycle> trace) => this.trace = trace;

        public void OnCycleStart(in CycleContext context)
        {
        }

        public void OnCycleEnd(in StepResult result) => trace.Add(result.Cycle);
    }
}
