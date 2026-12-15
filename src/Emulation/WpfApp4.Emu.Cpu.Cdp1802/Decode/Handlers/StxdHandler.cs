namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements STXD: stores D at R[X] and decrements R[X].</summary>
public static class StxdHandler
{
    /// <summary>Executes the STXD instruction step.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Handle(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.MemoryAccess.StoreXAndDecrement(ref state);
        host.ControlFlow.ContinueFetch(ref state);
    }
}
