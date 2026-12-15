namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Implements the PHI family: writes D into the high byte of R[N].</summary>
public static class PhiHandler
{
    /// <summary>Creates a handler for one register number.</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler bound to that register.</returns>
    public static OpcodeHandler ForRegister(byte register)
    {
        RegisterAccessHandlers.ValidateRegister(register);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            state.Registers[register] = (ushort)((state.Registers[register] & 0x00FF) | (state.D << 8));
            host.ControlFlow.ContinueFetch(ref state);
        };
    }
}
