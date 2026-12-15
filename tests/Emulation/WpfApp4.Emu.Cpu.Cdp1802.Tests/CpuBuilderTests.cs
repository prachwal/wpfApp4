using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Tests for the minimal CPU builder and the component lifecycle.</summary>
public sealed class CpuBuilderTests
{
    [Fact]
    public void Build_requires_a_memory_bus()
    {
        var builder = CpuBuilder.Minimal1802();

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void Minimal_builder_runs_ldi_str_idl()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0000, 0xF8);
        memory.Write(0x0001, 0x7E);
        memory.Write(0x0002, 0x51);
        memory.Write(0x0003, 0x00);
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .WithInitialState(state => state.Registers[1] = 0x0100)
            .Build();

        cpu.Run(100);

        Assert.Equal((byte)0x7E, cpu.State.D);
        Assert.Equal((byte)0x7E, memory.Read(0x0100));
        Assert.True(cpu.State.IsIdle);
    }

    [Fact]
    public void Initial_state_is_copied_on_build()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .WithInitialState(state => state.Registers[2] = 0x4321)
            .Build();

        Assert.Equal((ushort)0x4321, cpu.State.Registers[2]);
    }

    [Fact]
    public void Initial_state_is_deeply_copied_on_build()
    {
        CpuState? captured = null;
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithInitialState(state =>
            {
                state.Registers[1] = 0x0100;
                captured = state;
            })
            .Build();

        captured!.Registers[1] = 0x9999;
        captured.P = 5;

        Assert.Equal((ushort)0x0100, cpu.State.Registers[1]);
        Assert.Equal((byte)0, cpu.State.P);
    }

    [Fact]
    public void Continuation_state_survives_the_constructor_copy()
    {
        var state = new CpuState { Stage = 1, TempHigh = 0x7A };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), state);

        Assert.Equal((byte)1, cpu.State.Stage);
        Assert.Equal((byte)0x7A, cpu.State.TempHigh);
    }

    [Fact]
    public void Builder_rejects_out_of_range_register_selectors()
    {
        var builder = CpuBuilder.Minimal1802().WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        Assert.Throws<ArgumentOutOfRangeException>(
            () => builder.WithInitialState(state => state.P = 16));
    }

    [Fact]
    public void Builder_cannot_be_reused_after_build()
    {
        var builder = CpuBuilder.Minimal1802().WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build());
        builder.Build();

        Assert.Throws<InvalidOperationException>(() => builder.WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build()));
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void Custom_registry_replaces_the_default_one()
    {
        var calls = 0;
        var registry = OpcodeRegistryBuilder.Empty()
            .Register(0x10, (CpuHost host, ref CpuState state, in CycleContext _) =>
            {
                calls++;
                state.NextCycle = MachineCycle.S1;
            })
            .Finish();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x10);
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .UseRegistry(registry)
            .Build();

        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Handler_must_commit_a_next_cycle()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .Register(0x10, (CpuHost host, ref CpuState state, in CycleContext _) => { })
            .Finish();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x10);
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .UseRegistry(registry)
            .Build();
        cpu.Step();
        cpu.Step();

        Assert.Throws<InvalidOperationException>(() => cpu.Step());
    }

    [Fact]
    public void Builder_connects_io_and_q_output()
    {
        var sink = new CountingSink();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x7B);
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .WithIo(new SimpleIoBus())
            .WithQOutput(sink)
            .Build();

        cpu.Run(40);

        Assert.True(cpu.State.Q);
        Assert.Equal(1, sink.Count);
    }

    [Fact]
    public void Builder_io_bus_is_used_by_inp()
    {
        var io = new SimpleIoBus();
        io.Ports[2] = 0x5A;
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x6A);
        memory.Write(1, 0x00);
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .WithIo(io)
            .Build();
        cpu.Step();
        cpu.State.X = 1;
        cpu.State.Registers[1] = 0x0300;

        cpu.Step();
        cpu.Step();

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((byte)0x5A, memory.Read(0x0300));
    }

    [Fact]
    public void Initial_state_rejects_an_undefined_mode_or_dma_direction()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CpuBuilder.Minimal1802()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithInitialState(state => state.Mode = (CpuMode)0x7F));
        Assert.Throws<ArgumentOutOfRangeException>(() => CpuBuilder.Minimal1802()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithInitialState(state => state.Dma = (DmaDirection)0x7F));
    }

    [Fact]
    public void Builder_connects_the_dma_bus()
    {
        var dma = new SimpleDmaBus { Input = 0x5A };
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x00);
        var pins = new LinePins { DmaIn = true };
        var cpu = CpuBuilder.Minimal1802()
            .WithBus(memory)
            .WithPins(pins)
            .WithDma(dma)
            .Build();
        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.State.Registers[0] = 0x0300;

        cpu.Step();

        Assert.Equal((byte)0x5A, memory.Read(0x0300));
        Assert.Equal((ushort)0x0301, cpu.State.Registers[0]);
    }

    [Fact]
    public void Components_reject_a_second_attach()
    {
        var host = new CpuHost(new MemoryMapBuilder().Ram(0, 0x10000).Build());
        var component = new FetchDecodeComponent();
        component.Attach(host);

        Assert.Throws<InvalidOperationException>(() => component.Attach(host));
        Assert.Same(host, component.Host);
    }

    [Fact]
    public void Memory_access_component_requires_attachment()
    {
        var component = new MemoryAccessComponent();
        var state = new CpuState();

        Assert.Throws<InvalidOperationException>(() => component.ReadImmediate(ref state));
    }

    private sealed class SimpleIoBus : IPortBus
    {
        public byte[] Ports { get; } = new byte[8];

        public byte In(ushort port) => Ports[port];

        public void Out(ushort port, byte value) => Ports[port] = value;
    }

    private sealed class SimpleDmaBus : IDmaBus
    {
        public byte Input { get; set; }

        public byte ReadInput() => Input;

        public void WriteOutput(byte value)
        {
        }
    }

    private sealed class CountingSink : IQOutput
    {
        public int Count { get; private set; }

        public void OnQChanged(bool value) => Count++;
    }
}
