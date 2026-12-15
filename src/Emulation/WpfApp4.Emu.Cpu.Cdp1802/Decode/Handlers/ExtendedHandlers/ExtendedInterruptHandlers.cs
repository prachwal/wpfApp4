namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Short branches on the counter and external interrupt requests.</summary>
public static class ExtendedInterruptHandlers
{
    /// <summary>BCI: branches within the page when the counter interrupt is latched and clears it.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Bci(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!state.CounterInterrupt)
        {
            host.ControlFlow.SkipBytes(ref state, 1);
            host.ControlFlow.ContinueFetch(ref state);
            return;
        }

        var operandAddress = state.Registers[state.P];
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.CounterInterrupt = false;
        state.ToggleQ = false;
        host.ControlFlow.BranchTo(ref state, operand, operandAddress);
    }

    /// <summary>BXI: branches within the page while the external interrupt input is asserted.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Bxi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!host.Pins.Interrupt)
        {
            host.ControlFlow.SkipBytes(ref state, 1);
            host.ControlFlow.ContinueFetch(ref state);
            return;
        }

        var operandAddress = state.Registers[state.P];
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        host.ControlFlow.BranchTo(ref state, operand, operandAddress);
    }
}
