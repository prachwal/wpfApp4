namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements IDL: halts instruction fetch until a request is accepted.</summary>
public static class IdlHandler
{
    /// <summary>Executes the IDL instruction step.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Handle(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.ControlFlow.EnterIdle(ref state);
    }
}
