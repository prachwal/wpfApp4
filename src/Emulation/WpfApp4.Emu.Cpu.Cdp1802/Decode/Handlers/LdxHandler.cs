namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements LDX: loads M(R[X]) into D.</summary>
public static class LdxHandler
{
    /// <summary>Executes the LDX instruction step.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Handle(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.MemoryAccess.LoadX(ref state);
        host.ControlFlow.ContinueFetch(ref state);
    }
}
