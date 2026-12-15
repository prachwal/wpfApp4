namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements the LDA family: loads M(R[N]) into D and increments R[N].</summary>
public static class LdaHandler
{
    /// <summary>Creates a handler for one register number.</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler bound to that register.</returns>
    public static OpcodeHandler ForRegister(byte register)
    {
        if (register > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(register), "Register number must be between 0 and 15.");
        }

        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            state.D = host.MemoryAccess.LoadAndIncrement(ref state, register);
            host.ControlFlow.ContinueFetch(ref state);
        };
    }
}
