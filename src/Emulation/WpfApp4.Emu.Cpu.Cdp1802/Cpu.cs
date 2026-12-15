using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Cycle-stepped CDP1802 processor driven by an opcode registry.</summary>
public sealed partial class Cpu
{
    /// <summary>The exact processor model identifier stored in snapshots.</summary>
    public const string ModelName = "CDP1802";

    private readonly TimingComponent timing = new();
    private readonly FetchDecodeComponent fetchDecode = new();
    private readonly ICpuComponent[] components;
    private CpuState state;
    private bool inCycle;
    private bool trapSignalled;
    private bool pauseSignalled;

    /// <summary>Initializes a new instance of the <see cref="Cpu"/> class.</summary>
    /// <param name="memory">The memory bus used for instruction and data transfers.</param>
    /// <param name="initialState">The optional initial processor state.</param>
    /// <param name="profile">The optional timing profile; the hardware profile is the default.</param>
    /// <param name="pins">The optional external pin levels.</param>
    /// <param name="io">The optional I/O bus.</param>
    /// <param name="dma">The optional DMA bus.</param>
    /// <param name="observer">The optional cycle observer.</param>
    /// <param name="registry">The optional opcode registry; the complete CDP1802 one is the default.</param>
    /// <param name="qOutput">The optional sink notified when Q changes.</param>
    /// <param name="variant">The optional exact CPU variant; the base CDP1802 is the default.</param>
    /// <remarks>The hardware mode is latched from the supplied pin levels during construction.</remarks>
    public Cpu(
        IBus memory,
        CpuState? initialState = null,
        Cdp1802Profile? profile = null,
        LinePins? pins = null,
        IPortBus? io = null,
        IDmaBus? dma = null,
        ICycleObserver? observer = null,
        OpcodeRegistry? registry = null,
        IQOutput? qOutput = null,
        CpuVariant? variant = null)
    {
        Variant = variant ?? CpuVariant.Cdp1802;
        Profile = profile ?? Cdp1802Profile.Hardware;
        state = initialState is null ? new CpuState() : CpuStateCopier.Clone(initialState);
        Host = new CpuHost(memory, pins, io, dma, observer, registry, qOutput, Variant, state);
        state.Mode = Variant.ResolveMode(Host.Pins);
        if (state.Mode == CpuMode.Load && Host.Dma is null)
        {
            throw new InvalidOperationException("LOAD mode requires a DMA bus.");
        }

        timing.Attach(Host);
        fetchDecode.Attach(Host);
        var services = new List<ICpuComponent> { timing, fetchDecode, Host.Alu, Host.MemoryAccess, Host.ControlFlow, Host.Io, Host.InterruptDma };
        if (Host.CounterTimer is not null)
        {
            services.Add(Host.CounterTimer);
        }

        components = services.ToArray();
    }

    /// <summary>Gets the mutable processor state.</summary>
    public CpuState State => state;

    /// <summary>Gets the timing profile of this instance.</summary>
    public Cdp1802Profile Profile { get; }

    /// <summary>Gets the exact CPU variant of this instance.</summary>
    public CpuVariant Variant { get; }

    /// <summary>Gets the model name stored in snapshots and traps.</summary>
    public string Model => Variant.ModelName;

    /// <summary>Gets the internal memory overlay, when the variant has one.</summary>
    public VariantMemoryBus? VariantMemory => Host.VariantMemory;

    /// <summary>Gets the hardware mode selected by the current pin levels.</summary>
    public CpuMode Mode => Variant.ResolveMode(Host.Pins);

    private CpuHost Host { get; }

    /// <summary>Executes exactly one machine cycle.</summary>
    /// <returns>The status, cycle, and number of clocks consumed.</returns>
    public StepResult Step()
    {
        EnsureNotReentrant();
        inCycle = true;
        try
        {
            return StepCore();
        }
        finally
        {
            inCycle = false;
        }
    }

    /// <summary>Runs complete machine cycles up to the supplied T-state budget.</summary>
    /// <param name="clockBudget">The maximum number of clocks to consume.</param>
    /// <returns>The consumed clock count and the reason execution stopped.</returns>
    public RunResult Run(long clockBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(clockBudget);
        EnsureNotReentrant();
        long elapsed = 0;
        while (true)
        {
            var mode = Variant.ResolveMode(Host.Pins);
            if (mode is CpuMode.Pause or CpuMode.Reset)
            {
                var held = Step();
                return new RunResult(held.Status, elapsed);
            }

            if (CpuModeResolver.IsRunMode(mode) && state.Trap is not null)
            {
                if (!trapSignalled)
                {
                    trapSignalled = true;
                    RecordTerminalCycle(StepStatus.Trapped, 0);
                }

                return new RunResult(StepStatus.Trapped, elapsed);
            }

            if (elapsed >= clockBudget)
            {
                return new RunResult(StepStatus.BudgetExhausted, elapsed);
            }

            var nextCost = CostOf(mode);
            if (clockBudget - elapsed < nextCost)
            {
                return new RunResult(StepStatus.BudgetExhausted, elapsed);
            }

            var result = Step();
            if (result.Status != StepStatus.Executed || result.Clocks == 0)
            {
                return new RunResult(result.Status, elapsed);
            }

            elapsed += result.Clocks;
        }
    }

    /// <summary>Prepares the reset sequence without advancing time or executing instructions.</summary>
    public void Reset()
    {
        EnsureNotReentrant();
        var hadQ = state.Q;
        state.ResetExecution(Variant.ResolveMode(Host.Pins));
        state.Q = false;
        if (hadQ)
        {
            Host.QOutput?.OnQChanged(false);
        }

        trapSignalled = false;
        pauseSignalled = false;
        foreach (var component in components)
        {
            // The timer resets its edge history when it receives the reset signal below.
            if (component != Host.CounterTimer)
            {
                component.Reset();
            }
        }

        SignalComponents(CpuSignal.Reset);
    }

    /// <summary>Captures the full processor state after a committed cycle.</summary>
    /// <returns>The immutable snapshot.</returns>
    public CpuSnapshot Snapshot()
    {
        EnsureNotReentrant();
        var internalRam = Host.VariantMemory is null
            ? ReadOnlySpan<byte>.Empty
            : Host.VariantMemory.Ram.Span;
        return CpuSnapshot.Capture(
            state,
            Model,
            Profile.Signature,
            Host.Registry.Signature,
            Variant.LayoutSignature,
            internalRam,
            Host.VariantMemory?.RomFingerprint ?? string.Empty);
    }

    /// <summary>Restores a snapshot captured from a compatible configuration.</summary>
    /// <param name="snapshot">The snapshot to restore.</param>
    public void Restore(CpuSnapshot snapshot)
    {
        EnsureNotReentrant();
        ArgumentNullException.ThrowIfNull(snapshot);
        CpuSnapshot.ValidateAgainst(
            snapshot,
            Model,
            Profile.Signature,
            Host.Registry.Signature,
            Variant,
            Host.VariantMemory?.Ram.Length ?? 0,
            Host.VariantMemory?.RomFingerprint ?? string.Empty);
        var oldQ = state.Q;
        snapshot.ApplyTo(state);
        Host.VariantMemory?.LoadRam(snapshot.InternalRam.Span);
        if (oldQ != state.Q)
        {
            Host.QOutput?.OnQChanged(state.Q);
        }

        trapSignalled = state.Trap is not null;
        pauseSignalled = false;
    }

    private StepResult StepCore()
    {
        var mode = Variant.ResolveMode(Host.Pins);
        if (mode == CpuMode.Load && Host.Dma is null)
        {
            throw new InvalidOperationException("LOAD mode requires a DMA bus.");
        }

        if (CpuModeResolver.IsRunMode(mode) && Host.Dma is null && (Host.Pins.DmaIn || Host.Pins.DmaOut))
        {
            throw new InvalidOperationException("DMA requests require a DMA bus.");
        }

        state.Mode = mode;
        if (mode == CpuMode.Reset)
        {
            HoldReset();
            return new StepResult(StepStatus.Reset, state.Cycle, 0, state.Opcode);
        }

        if (mode == CpuMode.Pause)
        {
            return Pause();
        }

        if (mode == CpuMode.Load)
        {
            return StepLoad();
        }

        if (state.Cycle == MachineCycle.Load)
        {
            state.Cycle = MachineCycle.S0;
            state.NextCycle = MachineCycle.S0;
            state.Stage = 0;
            state.TempHigh = 0;
            state.Dma = DmaDirection.None;
        }

        if (state.Trap is not null)
        {
            if (!trapSignalled)
            {
                trapSignalled = true;
                SignalComponents(CpuSignal.Trap);
                RecordTerminalCycle(StepStatus.Trapped, 0);
            }

            return new StepResult(StepStatus.Trapped, state.Cycle, 0, state.Opcode);
        }

        if (pauseSignalled)
        {
            pauseSignalled = false;
            SignalComponents(CpuSignal.Resume);
        }

        var current = state.Cycle;
        var clocks = CostOf(mode);
        var totalClocks = ClockAfter(clocks);

        // Opcode is unknown before the S0 fetch, so the context reports zero for that cycle.
        var contextOpcode = current == MachineCycle.S0 ? (byte)0 : state.Opcode;
        var context = new CycleContext(current, contextOpcode, clocks, state.Stage);
        Host.Observer?.OnCycleStart(context);
        state.NextCycle = MachineCycle.None;
        timing.ExecuteCycle(ref state, context);
        fetchDecode.ExecuteCycle(ref state, context);
        Host.CounterTimer?.ExecuteCycle(ref state, context);
        Host.InterruptDma.ExecuteCycle(ref state, context);
        if (state.NextCycle == MachineCycle.None)
        {
            throw new InvalidOperationException("The cycle did not commit a next machine cycle.");
        }

        var previous = state.Cycle;
        state.Cycle = state.NextCycle;
        if (state.Cycle == MachineCycle.S0)
        {
            state.Stage = 0;
            state.TempHigh = 0;
            state.TempLow = 0;
        }
        else if (previous == MachineCycle.S1 && !state.IsIdle && state.Stage < byte.MaxValue)
        {
            state.Stage++;
        }

        state.TotalClocks = totalClocks;
        var result = new StepResult(StepStatus.Executed, current, clocks, state.Opcode);
        Host.Observer?.OnCycleEnd(result);
        return result;
    }

    private void HoldReset()
    {
        var hadQ = state.Q;
        state.ResetExecution(CpuMode.Reset);
        state.Q = false;
        trapSignalled = false;
        pauseSignalled = false;
        if (hadQ)
        {
            Host.QOutput?.OnQChanged(false);
        }
    }

    private StepResult Pause()
    {
        Host.CounterTimer?.AdvancePaused(ref state);
        if (!pauseSignalled)
        {
            pauseSignalled = true;
            SignalComponents(CpuSignal.Pause);
            RecordTerminalCycle(StepStatus.Paused, 0);
        }

        return new StepResult(StepStatus.Paused, state.Cycle, 0, state.Opcode);
    }

    private StepResult StepLoad()
    {
        var dma = Host.Dma ?? throw new InvalidOperationException("LOAD mode requires a DMA bus.");
        if (state.Cycle != MachineCycle.Load)
        {
            state.IsIdle = false;
            state.Dma = DmaDirection.None;
            state.Stage = 0;
            state.TempHigh = 0;
            state.Opcode = 0;
            state.ExtendedOpcode = 0;
            state.Trap = null;
            trapSignalled = false;
            pauseSignalled = false;
        }

        var clocks = Profile.Timing.NormalCycleClocks;
        var totalClocks = ClockAfter(clocks);

        var context = new CycleContext(MachineCycle.Load, 0, clocks, 0);
        Host.Observer?.OnCycleStart(context);
        var address = state.Registers[0];
        var value = dma.ReadInput();
        Host.Memory.Write(address, value);
        state.Registers[0] = unchecked((ushort)(state.Registers[0] + 1));
        state.NextCycle = MachineCycle.Load;
        state.Cycle = state.NextCycle;
        state.TotalClocks = totalClocks;
        var result = new StepResult(StepStatus.Executed, MachineCycle.Load, clocks, 0);
        Host.Observer?.OnCycleEnd(result);
        return result;
    }

    private void SignalComponents(CpuSignal signal)
    {
        foreach (var component in components)
        {
            component.OnSignal(signal);
        }
    }

    private int CostOf(CpuMode mode) => mode == CpuMode.Load
        ? Profile.Timing.NormalCycleClocks
        : TimingComponent.CycleClocks(state.Cycle, Profile.Timing);

    private long ClockAfter(int clocks)
    {
        if (state.TotalClocks > long.MaxValue - clocks)
        {
            throw new OverflowException("CPU clock counter would overflow.");
        }

        return state.TotalClocks + clocks;
    }

    private void RecordTerminalCycle(StepStatus status, int clocks)
    {
        if (Host.Observer is null)
        {
            return;
        }

        var context = new CycleContext(state.Cycle, state.Opcode, clocks, state.Stage);
        Host.Observer.OnCycleStart(context);
        Host.Observer.OnCycleEnd(new StepResult(status, state.Cycle, clocks, state.Opcode));
    }

    private void EnsureNotReentrant()
    {
        if (inCycle)
        {
            throw new InvalidOperationException("Reentrant processor calls are not allowed.");
        }
    }
}
