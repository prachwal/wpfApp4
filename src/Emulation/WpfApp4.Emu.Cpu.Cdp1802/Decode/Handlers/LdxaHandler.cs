namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements LDXA: loads M(R[X]) into D and increments R[X].</summary>
public static class LdxaHandler
{
    /// <summary>Executes the LDXA instruction step.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Handle(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = host.MemoryAccess.LoadXAndIncrement(ref state);
        host.ControlFlow.ContinueFetch(ref state);
    }
}
