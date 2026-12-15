namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Logic handlers: OR/AND/XOR and ORI/ANI/XRI.</summary>
public static class LogicHandlers
{
    /// <summary>OR: D OR M(R[X]); DF is preserved.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Or(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.Or(state.D, host.MemoryAccess.LoadX(ref state));
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>AND: D AND M(R[X]); DF is preserved.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void And(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.And(state.D, host.MemoryAccess.LoadX(ref state));
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>XOR: D XOR M(R[X]); DF is preserved.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Xor(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.Xor(state.D, host.MemoryAccess.LoadX(ref state));
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>ORI: D OR immediate; DF is preserved.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Ori(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.Or(state.D, host.MemoryAccess.ReadImmediate(ref state));
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>ANI: D AND immediate; DF is preserved.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Ani(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.And(state.D, host.MemoryAccess.ReadImmediate(ref state));
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>XRI: D XOR immediate; DF is preserved.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Xri(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.Alu.Xor(state.D, host.MemoryAccess.ReadImmediate(ref state));
        host.ControlFlow.ContinueFetch(ref state);
    }
}
