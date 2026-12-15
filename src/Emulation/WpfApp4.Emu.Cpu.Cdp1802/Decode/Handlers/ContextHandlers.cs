namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Context save/restore instructions: SAV, MARK, RET, DIS.</summary>
public static class ContextHandlers
{
    /// <summary>SAV: stores T at M(R[X]).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sav(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Memory.Write(state.Registers[state.X], state.T);
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>MARK: saves X:P in T and M(R[2]), then switches X to P.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Mark(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.T = (byte)((state.X << 4) | state.P);
        host.Memory.Write(state.Registers[2], state.T);
        state.X = state.P;
        state.Registers[2]--;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>RET: restores X:P from M(R[oldX]), enables interrupts and pops the stack.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Ret(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        RestoreContext(host, ref state);
        state.IE = true;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>DIS: like RET but disables interrupts.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dis(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var saved = host.Memory.Read(state.Registers[state.X]);
        state.Registers[state.X]++;
        state.X = (byte)(saved >> 4);
        state.P = (byte)(saved & 0x0F);
        state.IE = false;
        host.ControlFlow.ContinueFetch(ref state);
    }

    private static void RestoreContext(CpuHost host, ref CpuState state)
    {
        var saved = host.Memory.Read(state.Registers[state.X]);
        state.Registers[state.X]++;
        state.X = (byte)(saved >> 4);
        state.P = (byte)(saved & 0x0F);
    }
}
