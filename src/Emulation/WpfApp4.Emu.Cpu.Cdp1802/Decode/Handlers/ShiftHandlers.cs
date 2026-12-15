namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Shift handlers: SHR/SHRC and SHL/SHLC.</summary>
public static class ShiftHandlers
{
    /// <summary>SHR: shifts D right; DF receives the shifted-out bit.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Shr(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.ShiftRight(state.D, false, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SHRC: shifts D right through DF.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Shrc(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.ShiftRight(state.D, state.DF, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SHL: shifts D left; DF receives the shifted-out bit.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Shl(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.ShiftLeft(state.D, false, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SHLC: shifts D left through DF.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Shlc(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.ShiftLeft(state.D, state.DF, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }
}
