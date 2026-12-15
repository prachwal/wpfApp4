namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements the GLO family: loads the low byte of R[N] into D.</summary>
public static class GloHandler
{
    /// <summary>Creates a handler for one register number.</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler bound to that register.</returns>
    public static OpcodeHandler ForRegister(byte register)
    {
        RegisterAccessHandlers.ValidateRegister(register);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            state.D = RegisterAccessHandlers.Low(state.Registers[register]);
            host.ControlFlow.ContinueFetch(ref state);
        };
    }
}
