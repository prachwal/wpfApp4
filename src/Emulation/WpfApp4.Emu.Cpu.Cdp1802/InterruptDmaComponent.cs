namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>DMA execution, interrupt entry and request arbitration.</summary>
public sealed class InterruptDmaComponent : ICpuComponent
{
    private CpuHost? attachedHost;

    /// <summary>Gets the attached host, if any.</summary>
    public CpuHost? Host => attachedHost;

    /// <summary>Attaches the component to its owning CPU host.</summary>
    /// <param name="host">The host that provides processor services.</param>
    public void Attach(CpuHost host)
    {
        if (attachedHost is not null)
        {
            throw new InvalidOperationException("The component is already attached to a host.");
        }

        attachedHost = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Resets component-local state.</summary>
    public void Reset()
    {
    }

    /// <summary>Executes S2/S3 or performs end-of-instruction arbitration.</summary>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public void ExecuteCycle(ref CpuState state, in CycleContext context)
    {
        switch (context.Cycle)
        {
            case MachineCycle.S2:
                ExecuteDma(ref state);
                return;
            case MachineCycle.S3:
                ExecuteInterrupt(ref state);
                return;
            default:
                break;
        }

        if (context.Cycle != MachineCycle.S1)
        {
            return;
        }

        if (state.NextCycle != MachineCycle.S0
            && !(state.IsIdle && state.NextCycle == MachineCycle.S1))
        {
            return;
        }

        Arbitrate(ref state);
    }

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    public void OnSignal(CpuSignal signal)
    {
    }

    private static void Accept(ref CpuState state, DmaDirection direction)
    {
        state.Dma = direction;
        state.IsIdle = false;
        state.NextCycle = direction == DmaDirection.None ? MachineCycle.S3 : MachineCycle.S2;
    }

    private static void ExecuteInterrupt(ref CpuState state)
    {
        state.T = (byte)((state.X << 4) | state.P);
        state.X = 2;
        state.P = 1;
        state.IE = false;
        state.Dma = DmaDirection.None;
        state.NextCycle = MachineCycle.S0;
    }

    private void Arbitrate(ref CpuState state)
    {
        var host = RequireHost();
        if (host.Pins.DmaIn)
        {
            Accept(ref state, DmaDirection.In);
        }
        else if (host.Pins.DmaOut)
        {
            Accept(ref state, DmaDirection.Out);
        }
        else if (state.IE
            && ((state.ExternalInterruptEnable && host.Pins.Interrupt)
                || (state.CounterInterruptEnable && state.CounterInterrupt)))
        {
            Accept(ref state, DmaDirection.None);
        }
    }

    private void ExecuteDma(ref CpuState state)
    {
        var host = RequireHost();
        var dma = host.Dma ?? throw new InvalidOperationException("No DMA bus is connected.");
        if (state.Dma == DmaDirection.In)
        {
            host.Memory.Write(state.Registers[0], dma.ReadInput());
            state.Registers[0] = unchecked((ushort)(state.Registers[0] + 1));
        }
        else if (state.Dma == DmaDirection.Out)
        {
            dma.WriteOutput(host.Memory.Read(state.Registers[0]));
            state.Registers[0] = unchecked((ushort)(state.Registers[0] + 1));
        }
        else
        {
            throw new InvalidOperationException("S2 requires an accepted DMA direction.");
        }

        state.Dma = DmaDirection.None;
        state.NextCycle = MachineCycle.S0;
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
