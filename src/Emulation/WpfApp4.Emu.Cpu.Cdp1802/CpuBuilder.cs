using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Builder producing a frozen <see cref="Cpu"/> configuration.</summary>
public sealed class CpuBuilder
{
    private IBus? memory;
    private CpuState? initialState;
    private Cdp1802Profile? profile;
    private LinePins? pins;
    private OpcodeRegistry? registry;
    private ICycleObserver? observer;
    private IPortBus? io;
    private IDmaBus? dma;
    private IQOutput? qOutput;
    private CpuVariant variant = CpuVariant.Cdp1802;
    private ReadOnlyMemory<byte>? romImage;
    private ushort romStart;
    private ushort ramStart;
    private bool ramConfigured;
    private bool built;
    private bool requiresCompleteModel;

    private CpuBuilder()
    {
    }

    /// <summary>Creates a builder for the compatibility configuration without mandatory adapters.</summary>
    /// <returns>The minimal builder.</returns>
    public static CpuBuilder Minimal1802() => new();

    /// <summary>Creates a builder for the complete CDP1802 configuration.</summary>
    /// <returns>The full-model builder; I/O and DMA adapters are required at build time.</returns>
    public static CpuBuilder Cdp1802() => new() { requiresCompleteModel = true };

    /// <summary>Creates a builder for the complete CDP1804AC configuration.</summary>
    /// <returns>The builder; a 2 KiB internal ROM, RAM start, I/O and DMA are required at build time.</returns>
    /// <remarks>Default pins (CLEAR=WAIT=1) select RUN(RAM only); use CLEAR=WAIT=0 to execute from internal ROM/RAM.</remarks>
    public static CpuBuilder Cdp1804Ac() => new()
    {
        variant = CpuVariant.Cdp1804Ac,
        requiresCompleteModel = true,
    };

    /// <summary>Creates a builder for the complete CDP1805AC configuration.</summary>
    /// <returns>The builder; I/O and DMA are required at build time.</returns>
    public static CpuBuilder Cdp1805Ac() => new()
    {
        variant = CpuVariant.Cdp1805Ac,
        requiresCompleteModel = true,
    };

    /// <summary>Creates a builder for the complete CDP1806AC configuration.</summary>
    /// <returns>The builder; I/O and DMA are required at build time.</returns>
    public static CpuBuilder Cdp1806Ac() => new()
    {
        variant = CpuVariant.Cdp1806Ac,
        requiresCompleteModel = true,
    };

    /// <summary>Connects the required memory bus.</summary>
    /// <param name="bus">The memory bus.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithBus(IBus bus)
    {
        EnsureNotBuilt();
        memory = bus ?? throw new ArgumentNullException(nameof(bus));
        return this;
    }

    /// <summary>Selects the timing profile.</summary>
    /// <param name="timingProfile">The timing profile.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithProfile(Cdp1802Profile timingProfile)
    {
        EnsureNotBuilt();
        profile = timingProfile ?? throw new ArgumentNullException(nameof(timingProfile));
        return this;
    }

    /// <summary>Connects external pin levels.</summary>
    /// <param name="linePins">The pin levels.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithPins(LinePins linePins)
    {
        EnsureNotBuilt();
        pins = linePins ?? throw new ArgumentNullException(nameof(linePins));
        return this;
    }

    /// <summary>Connects a cycle observer.</summary>
    /// <param name="cycleObserver">The observer that records committed cycles.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithObserver(ICycleObserver cycleObserver)
    {
        EnsureNotBuilt();
        observer = cycleObserver ?? throw new ArgumentNullException(nameof(cycleObserver));
        return this;
    }

    /// <summary>Connects the I/O bus used by INP and OUT.</summary>
    /// <param name="ioBus">The I/O bus.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithIo(IPortBus ioBus)
    {
        EnsureNotBuilt();
        io = ioBus ?? throw new ArgumentNullException(nameof(ioBus));
        return this;
    }

    /// <summary>Connects the DMA bus used by S2 cycles.</summary>
    /// <param name="dmaBus">The DMA bus.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithDma(IDmaBus dmaBus)
    {
        EnsureNotBuilt();
        dma = dmaBus ?? throw new ArgumentNullException(nameof(dmaBus));
        return this;
    }

    /// <summary>Connects the sink notified when Q changes.</summary>
    /// <param name="sink">The Q output sink.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithQOutput(IQOutput sink)
    {
        EnsureNotBuilt();
        qOutput = sink ?? throw new ArgumentNullException(nameof(sink));
        return this;
    }

    /// <summary>Configures the internal ROM image and its start address.</summary>
    /// <param name="image">The ROM image; its size must match the selected model.</param>
    /// <param name="start">The start address, aligned to 2 KiB.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithInternalRom(ReadOnlyMemory<byte> image, ushort start = 0)
    {
        EnsureNotBuilt();
        romImage = image;
        romStart = start;
        return this;
    }

    /// <summary>Configures the start address of the internal RAM block.</summary>
    /// <param name="start">The start address, aligned to 64 bytes.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithInternalRam(ushort start = 0)
    {
        EnsureNotBuilt();
        ramStart = start;
        ramConfigured = true;
        return this;
    }

    /// <summary>Uses a frozen opcode registry.</summary>
    /// <param name="opcodeRegistry">The frozen registry.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder UseRegistry(OpcodeRegistry opcodeRegistry)
    {
        EnsureNotBuilt();
        registry = opcodeRegistry ?? throw new ArgumentNullException(nameof(opcodeRegistry));
        return this;
    }

    /// <summary>Configures the initial processor state.</summary>
    /// <param name="configure">The callback applied to a temporary state.</param>
    /// <returns>This builder, for chaining.</returns>
    public CpuBuilder WithInitialState(Action<CpuState> configure)
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(configure);
        var state = new CpuState();
        configure(state);
        ValidateState(state);
        initialState = state;
        return this;
    }

    /// <summary>Validates the configuration and creates the processor.</summary>
    /// <returns>The configured processor.</returns>
    public Cpu Build()
    {
        EnsureNotBuilt();
        if (memory is null)
        {
            throw new InvalidOperationException("A memory bus is required.");
        }

        if (requiresCompleteModel && io is null)
        {
            throw new InvalidOperationException($"The complete {variant.ModelName} preset requires an I/O bus.");
        }

        if (requiresCompleteModel && dma is null)
        {
            throw new InvalidOperationException($"The complete {variant.ModelName} preset requires a DMA bus.");
        }

        if (variant.RomSize > 0 && romImage is null)
        {
            throw new InvalidOperationException($"The complete {variant.ModelName} preset requires a {variant.RomSize}-byte internal ROM image.");
        }

        if (variant.RomSize == 0 && romImage is not null)
        {
            throw new InvalidOperationException($"The {variant.ModelName} model has no internal ROM.");
        }

        if (variant.RamSize > 0 && !ramConfigured)
        {
            throw new InvalidOperationException($"The complete {variant.ModelName} preset requires an internal RAM start address.");
        }

        if (variant.RamSize == 0 && ramConfigured)
        {
            throw new InvalidOperationException($"The {variant.ModelName} model has no internal RAM.");
        }

        var rom = romImage is null ? ReadOnlySpan<byte>.Empty : romImage.Value.Span;
        var configuredVariant = variant.WithMemory(rom, romStart, ramStart);
        var state = initialState is null ? null : CpuStateCopier.Clone(initialState);
        var selectedRegistry = registry
            ?? (requiresCompleteModel && variant.Kind != CpuVariantKind.Cdp1802
                ? Cdp1804ExtendedRegistry.CreateFull()
                : requiresCompleteModel
                    ? Cdp1802Registry.Create()
                    : Minimal1802Registry.Create());
        if (variant.Kind != CpuVariantKind.Cdp1802 && selectedRegistry.Extended is null)
        {
            throw new InvalidOperationException($"The {variant.ModelName} model requires the extended 68 registry.");
        }

        var cpu = new Cpu(
            memory,
            state,
            profile,
            pins,
            io,
            dma,
            observer: observer,
            registry: selectedRegistry,
            qOutput: qOutput,
            variant: configuredVariant);
        built = true;
        return cpu;
    }

    private static void ValidateState(CpuState state)
    {
        if (state.P > 0x0F || state.X > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(state), "P and X must be between 0 and 15.");
        }

        if (!Enum.IsDefined(state.Mode))
        {
            throw new ArgumentOutOfRangeException(nameof(state), "The hardware mode must be a defined value.");
        }

        if (!Enum.IsDefined(state.CounterMode))
        {
            throw new ArgumentOutOfRangeException(nameof(state), "The counter mode must be a defined value.");
        }

        if (!Enum.IsDefined(state.Dma))
        {
            throw new ArgumentOutOfRangeException(nameof(state), "The DMA direction must be a defined value.");
        }

        if (!Enum.IsDefined(state.Cycle) || !Enum.IsDefined(state.NextCycle)
            || state.Cycle == MachineCycle.None || state.NextCycle == MachineCycle.None)
        {
            throw new ArgumentOutOfRangeException(nameof(state), "Machine cycles must be defined values.");
        }
    }

    private void EnsureNotBuilt()
    {
        if (built)
        {
            throw new InvalidOperationException("The builder has already produced a processor.");
        }
    }
}
