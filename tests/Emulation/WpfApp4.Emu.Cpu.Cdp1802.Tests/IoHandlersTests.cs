using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>INP/OUT and Q output tests.</summary>
public sealed class IoHandlersTests
{
    [Theory]
    [InlineData((byte)0x69, 1)]
    [InlineData((byte)0x6A, 2)]
    [InlineData((byte)0x6B, 3)]
    [InlineData((byte)0x6C, 4)]
    [InlineData((byte)0x6D, 5)]
    [InlineData((byte)0x6E, 6)]
    [InlineData((byte)0x6F, 7)]
    public void Inp_reads_the_selected_port_without_incrementing_rx(byte opcode, byte port)
    {
        var io = new TestIoBus();
        io.Ports[port] = 0x5A;
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, 0x00);
        var cpu = new Cpu(memory, io: io);
        cpu.Step();
        cpu.State.X = 3;
        cpu.State.Registers[3] = 0x0300;

        TwoCycles(cpu);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((byte)0x5A, memory.Read(0x0300));
        Assert.Equal((ushort)0x0300, cpu.State.Registers[3]);
        Assert.Equal(port, io.LastReadPort);
    }

    [Theory]
    [InlineData((byte)0x61, 1)]
    [InlineData((byte)0x62, 2)]
    [InlineData((byte)0x63, 3)]
    [InlineData((byte)0x64, 4)]
    [InlineData((byte)0x65, 5)]
    [InlineData((byte)0x66, 6)]
    [InlineData((byte)0x67, 7)]
    public void Out_writes_memory_to_the_port_and_increments_rx(byte opcode, byte port)
    {
        var io = new TestIoBus();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, 0x00);
        memory.Write(0x0300, 0x7E);
        var cpu = new Cpu(memory, io: io);
        cpu.Step();
        cpu.State.X = 3;
        cpu.State.Registers[3] = 0x0300;

        TwoCycles(cpu);

        Assert.Equal((byte)0x7E, io.Ports[port]);
        Assert.Equal((ushort)0x0301, cpu.State.Registers[3]);
    }

    [Fact]
    public void Out_wraps_rx_at_ffff()
    {
        var io = new TestIoBus();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x61);
        memory.Write(1, 0x00);
        memory.Write(0xFFFF, 0x11);
        var cpu = new Cpu(memory, io: io);
        cpu.Step();
        cpu.State.X = 3;
        cpu.State.Registers[3] = 0xFFFF;

        TwoCycles(cpu);

        Assert.Equal((byte)0x11, io.Ports[1]);
        Assert.Equal((ushort)0x0000, cpu.State.Registers[3]);
    }

    [Fact]
    public void Inp_with_x_equal_to_the_port_uses_the_same_register()
    {
        var io = new TestIoBus();
        io.Ports[3] = 0x42;
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x6B);
        memory.Write(1, 0x00);
        var cpu = new Cpu(memory, io: io);
        cpu.Step();
        cpu.State.X = 3;
        cpu.State.Registers[3] = 0x0400;

        TwoCycles(cpu);

        Assert.Equal((byte)0x42, cpu.State.D);
        Assert.Equal((byte)0x42, memory.Read(0x0400));
        Assert.Equal((ushort)0x0400, cpu.State.Registers[3]);
    }

    [Fact]
    public void Io_operations_without_a_bus_are_rejected()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x69);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 1;
        cpu.State.Registers[1] = 0x0300;
        cpu.Step();

        Assert.Throws<InvalidOperationException>(() => cpu.Step());
    }

    [Theory]
    [InlineData((byte)0x7B, true)]
    [InlineData((byte)0x7A, false)]
    public void Seq_and_req_drive_the_single_q_source(byte opcode, bool expected)
    {
        var sink = new CountingQOutput();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        var cpu = new Cpu(memory, qOutput: sink);
        cpu.Step();
        cpu.State.Q = !expected;

        TwoCycles(cpu);

        Assert.Equal(expected, cpu.State.Q);
        Assert.Equal(expected, sink.Last);
        Assert.Equal(1, sink.Count);
    }

    [Fact]
    public void Q_change_is_not_reported_when_the_value_does_not_change()
    {
        var sink = new CountingQOutput();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x7B);
        var cpu = new Cpu(memory, qOutput: sink);
        cpu.Step();
        cpu.State.Q = true;

        TwoCycles(cpu);

        Assert.True(cpu.State.Q);
        Assert.Equal(0, sink.Count);
    }

    [Fact]
    public void Q_is_reported_when_reset_clears_it()
    {
        var sink = new CountingQOutput();
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), qOutput: sink);
        cpu.State.Q = true;

        cpu.Reset();

        Assert.False(cpu.State.Q);
        Assert.Equal(1, sink.Count);
        Assert.False(sink.Last);
    }

    [Fact]
    public void Restore_reports_a_q_change_to_the_sink()
    {
        var sink = new CountingQOutput();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var cpu = new Cpu(memory, qOutput: sink);
        cpu.Step();
        cpu.State.Q = true;
        var snapshot = cpu.Snapshot();
        cpu.State.Q = false;
        sink.Reset();

        cpu.Restore(snapshot);

        Assert.True(cpu.State.Q);
        Assert.Equal(1, sink.Count);
    }

    [Fact]
    public void Restore_does_not_report_when_q_is_unchanged()
    {
        var sink = new CountingQOutput();
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), qOutput: sink);
        var snapshot = cpu.Snapshot();
        sink.Reset();

        cpu.Restore(snapshot);

        Assert.Equal(0, sink.Count);
    }

    [Fact]
    public void Io_component_validates_port_numbers()
    {
        var io = new IoComponent();
        io.Attach(new CpuHost(new MemoryMapBuilder().Ram(0, 0x10000).Build(), io: new TestIoBus()));

        Assert.Throws<ArgumentOutOfRangeException>(() => io.ReadPort(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => io.WritePort(8, 0x00));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void Handler_factories_reject_ports_outside_one_to_seven(byte port)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WpfApp4.Emu.Cpu.Cdp1802.Handlers.IoHandlers.Inp(port));
        Assert.Throws<ArgumentOutOfRangeException>(() => WpfApp4.Emu.Cpu.Cdp1802.Handlers.IoHandlers.Out(port));
    }

    [Fact]
    public void Trace_observer_without_io_bus_rejects_port_transfers()
    {
        var observer = new CycleTraceObserver(new MemoryMapBuilder().Ram(0, 0x10000).Build(), Cdp1802Profile.Hardware);

        Assert.Throws<InvalidOperationException>(() => observer.In(1));
        Assert.Throws<InvalidOperationException>(() => observer.Out(1, 0x00));
    }

    [Fact]
    public void Port_transfers_outside_a_cycle_are_counted_as_discarded()
    {
        var io = new TestIoBus();
        var observer = new CycleTraceObserver(new MemoryMapBuilder().Ram(0, 0x10000).Build(), Cdp1802Profile.Hardware, io);

        observer.Out(1, 0x55);

        Assert.Equal(1, observer.DiscardedTransfers);
        Assert.Equal((byte)0x55, io.Ports[1]);
    }

    [Fact]
    public void Inp_trace_records_the_port_read_before_the_memory_write()
    {
        var io = new TestIoBus();
        io.Ports[1] = 0x99;
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x69);
        memory.Write(1, 0x00);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware, io);
        var cpu = new Cpu(observer, io: observer, observer: observer);
        cpu.Step();
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0300;

        TwoCycles(cpu);

        var transfers = observer.Capture().Entries.ToArray()[2].Transfers.ToArray();
        Assert.Equal(2, transfers.Length);
        Assert.Equal(TraceTransferKind.PortRead, transfers[0].Kind);
        Assert.Equal(TraceTransferKind.Write, transfers[1].Kind);
        Assert.Equal((ushort)0x0300, transfers[1].Address);
    }

    [Fact]
    public void Out_trace_records_the_memory_read_before_the_port_write()
    {
        var io = new TestIoBus();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x61);
        memory.Write(1, 0x00);
        memory.Write(0x0300, 0x77);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware, io);
        var cpu = new Cpu(observer, io: observer, observer: observer);
        cpu.Step();
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0300;

        TwoCycles(cpu);

        var transfers = observer.Capture().Entries.ToArray()[2].Transfers.ToArray();
        Assert.Equal(2, transfers.Length);
        Assert.Equal(TraceTransferKind.Read, transfers[0].Kind);
        Assert.Equal(TraceTransferKind.PortWrite, transfers[1].Kind);
        Assert.Equal((byte)0x77, transfers[1].Value);
    }

    private static void TwoCycles(Cpu cpu)
    {
        cpu.Step();
        cpu.Step();
    }

    private sealed class TestIoBus : IPortBus
    {
        public byte[] Ports { get; } = new byte[8];

        public byte LastReadPort { get; private set; }

        public byte In(ushort port)
        {
            LastReadPort = unchecked((byte)port);
            return Ports[port];
        }

        public void Out(ushort port, byte value) => Ports[port] = value;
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

        public void Reset()
        {
            Count = 0;
            Last = false;
        }
    }
}
