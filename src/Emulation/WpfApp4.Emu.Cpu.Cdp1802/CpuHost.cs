using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Services shared with attached components.</summary>
public sealed class CpuHost
{
    private static readonly OpcodeRegistry DefaultRegistry = Cdp1802Registry.Create();

    /// <summary>Initializes a new instance of the <see cref="CpuHost"/> class.</summary>
    /// <param name="memory">The required memory bus.</param>
    /// <param name="pins">The optional external pin levels.</param>
    /// <param name="io">The optional I/O bus.</param>
    /// <param name="dma">The optional DMA bus.</param>
    /// <param name="observer">The optional cycle observer.</param>
    /// <param name="registry">The optional opcode registry; the complete CDP1802 one is the default.</param>
    /// <param name="qOutput">The optional sink notified when Q changes.</param>
    /// <param name="variant">The optional exact CPU variant; the base CDP1802 is the default.</param>
    /// <param name="state">The processor state used by variant memory selection.</param>
    public CpuHost(
        IBus memory,
        LinePins? pins = null,
        IPortBus? io = null,
        IDmaBus? dma = null,
        ICycleObserver? observer = null,
        OpcodeRegistry? registry = null,
        IQOutput? qOutput = null,
        CpuVariant? variant = null,
        CpuState? state = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        Variant = variant ?? CpuVariant.Cdp1802;
        if (Variant.RomSize > 0 && Variant.RomImage.IsEmpty)
        {
            throw new ArgumentException("The selected variant requires an internal ROM image.", nameof(variant));
        }

        Pins = pins ?? new LinePins();
        if (Variant.HasInternalMemory)
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state), "Variant memory requires processor state.");
            }

            VariantMemory = new VariantMemoryBus(memory, Variant, state, Pins);
        }

        Memory = VariantMemory ?? memory;
        IoBus = io;
        Dma = dma;
        Observer = observer;
        Registry = registry ?? DefaultRegistry;
        QOutput = qOutput;
        MemoryAccess = new MemoryAccessComponent();
        MemoryAccess.Attach(this);
        ControlFlow = new ControlFlowComponent();
        ControlFlow.Attach(this);
        Alu = new AluComponent();
        Alu.Attach(this);
        Io = new IoComponent();
        Io.Attach(this);
        InterruptDma = new InterruptDmaComponent();
        InterruptDma.Attach(this);
        if (Variant.HasTimer)
        {
            CounterTimer = new CounterTimerComponent();
            CounterTimer.Attach(this);
        }
    }

    /// <summary>Gets the memory bus, including the internal variant overlay when present.</summary>
    public IBus Memory { get; }

    /// <summary>Gets the exact CPU variant.</summary>
    public CpuVariant Variant { get; }

    /// <summary>Gets the model name stored in traps and snapshots.</summary>
    public string ModelName => Variant.ModelName;

    /// <summary>Gets the internal memory overlay, when the variant has one.</summary>
    public VariantMemoryBus? VariantMemory { get; }

    /// <summary>Gets the counter/timer component, when the variant has one.</summary>
    public CounterTimerComponent? CounterTimer { get; }

    /// <summary>Gets the externally supplied pin levels.</summary>
    public LinePins Pins { get; }

    /// <summary>Gets the I/O bus, when the configuration provides one.</summary>
    public IPortBus? IoBus { get; }

    /// <summary>Gets the DMA bus, when the configuration provides one.</summary>
    public IDmaBus? Dma { get; }

    /// <summary>Gets the cycle observer, when the host installed one.</summary>
    public ICycleObserver? Observer { get; }

    /// <summary>Gets the frozen opcode registry used by fetch and decode.</summary>
    public OpcodeRegistry Registry { get; }

    /// <summary>Gets the memory transfer services used by handlers.</summary>
    public MemoryAccessComponent MemoryAccess { get; }

    /// <summary>Gets the control-flow services used by handlers.</summary>
    public ControlFlowComponent ControlFlow { get; }

    /// <summary>Gets the arithmetic and logic services used by handlers.</summary>
    public AluComponent Alu { get; }

    /// <summary>Gets the port and Q services used by handlers.</summary>
    public IoComponent Io { get; }

    /// <summary>Gets the optional sink notified when Q changes.</summary>
    public IQOutput? QOutput { get; }

    /// <summary>Gets the DMA, interrupt and arbitration services.</summary>
    public InterruptDmaComponent InterruptDma { get; }
}
