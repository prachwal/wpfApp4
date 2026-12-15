using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802.Trace;

/// <summary>Records committed cycles and the memory transfers performed inside them.</summary>
/// <remarks>
/// Pass the same instance as the memory bus and the cycle observer. The trace path
/// allocates per cycle on purpose; it is a diagnostic tool, not the hot execution path.
/// Memory, I/O port and DMA transfers are observed when the matching buses are supplied.
/// </remarks>
public sealed class CycleTraceObserver : ICycleObserver, IBus, IPortBus, IDmaBus
{
    private readonly IBus inner;
    private readonly IPortBus? io;
    private readonly IDmaBus? dma;
    private readonly List<TraceEntry> entries = [];
    private readonly List<TraceTransfer> pendingTransfers = [];
    private long clocks;
    private bool inCycle;
    private byte pendingStage;

    /// <summary>Initializes a new instance of the <see cref="CycleTraceObserver"/> class.</summary>
    /// <param name="inner">The memory bus that performs the real transfers.</param>
    /// <param name="profile">The timing profile of the observed processor.</param>
    /// <param name="io">The optional I/O bus observed for port transfers.</param>
    /// <param name="dma">The optional DMA bus observed for S2 transfers.</param>
    public CycleTraceObserver(IBus inner, Cdp1802Profile profile, IPortBus? io = null, IDmaBus? dma = null)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        this.io = io;
        this.dma = dma;
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
    }

    /// <summary>Gets the processor model.</summary>
    public string Model { get; } = Cpu.ModelName;

    /// <summary>Gets the timing profile signature.</summary>
    public Cdp1802Profile Profile { get; }

    /// <summary>Gets the accumulated clocks.</summary>
    public long Clocks => clocks;

    /// <summary>Gets the number of recorded cycles.</summary>
    public int Count => entries.Count;

    /// <summary>Gets the number of transfers performed outside a machine cycle.</summary>
    public int DiscardedTransfers { get; private set; }

    /// <summary>Captures the trace recorded so far.</summary>
    /// <returns>The immutable trace.</returns>
    public CycleTrace Capture() => new(Model, Profile.Signature, entries, clocks);

    /// <inheritdoc />
    public byte Read(uint address)
    {
        var value = inner.Read(address);
        Record(new TraceTransfer(TraceTransferKind.Read, unchecked((ushort)address), value));
        return value;
    }

    /// <inheritdoc />
    public void Write(uint address, byte value)
    {
        inner.Write(address, value);
        Record(new TraceTransfer(TraceTransferKind.Write, unchecked((ushort)address), value));
    }

    /// <inheritdoc />
    public byte In(ushort port)
    {
        var bus = io ?? throw new InvalidOperationException("No I/O bus is attached to the trace observer.");
        var value = bus.In(port);
        Record(new TraceTransfer(TraceTransferKind.PortRead, port, value));
        return value;
    }

    /// <inheritdoc />
    public void Out(ushort port, byte value)
    {
        var bus = io ?? throw new InvalidOperationException("No I/O bus is attached to the trace observer.");
        bus.Out(port, value);
        Record(new TraceTransfer(TraceTransferKind.PortWrite, port, value));
    }

    /// <inheritdoc />
    public byte ReadInput()
    {
        var bus = dma ?? throw new InvalidOperationException("No DMA bus is attached to the trace observer.");
        var value = bus.ReadInput();
        Record(new TraceTransfer(TraceTransferKind.DmaIn, 0, value));
        return value;
    }

    /// <inheritdoc />
    public void WriteOutput(byte value)
    {
        var bus = dma ?? throw new InvalidOperationException("No DMA bus is attached to the trace observer.");
        bus.WriteOutput(value);
        Record(new TraceTransfer(TraceTransferKind.DmaOut, 0, value));
    }

    /// <inheritdoc />
    public void OnCycleStart(in CycleContext context)
    {
        inCycle = true;
        pendingStage = context.Stage;
        pendingTransfers.Clear();
    }

    /// <inheritdoc />
    public void OnCycleEnd(in StepResult result)
    {
        var before = clocks;
        clocks += result.Clocks;
        entries.Add(new TraceEntry(
            entries.Count,
            result.Status,
            result.Cycle,
            result.Opcode,
            pendingStage,
            before,
            clocks,
            pendingTransfers));
        pendingTransfers.Clear();
        inCycle = false;
    }

    private void Record(TraceTransfer transfer)
    {
        if (inCycle)
        {
            pendingTransfers.Add(transfer);
        }
        else
        {
            DiscardedTransfers++;
        }
    }
}
