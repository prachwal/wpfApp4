namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Register selectors, increments and decrements.</summary>
public static class RegisterHandlers
{
    /// <summary>Creates SEP: selects the program-counter register.</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Sep(byte register)
    {
        Validate(register);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
            host.ControlFlow.SelectP(ref state, register);
    }

    /// <summary>Creates SEX: selects the data-pointer register.</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Sex(byte register)
    {
        Validate(register);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
            host.ControlFlow.SelectX(ref state, register);
    }

    /// <summary>Creates INC: increments R[N].</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Inc(byte register)
    {
        Validate(register);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            state.Registers[register]++;
            host.ControlFlow.ContinueFetch(ref state);
        };
    }

    /// <summary>Creates DEC: decrements R[N].</summary>
    /// <param name="register">The register number, from 0 to 15.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Dec(byte register)
    {
        Validate(register);
        return (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            state.Registers[register]--;
            host.ControlFlow.ContinueFetch(ref state);
        };
    }

    private static void Validate(byte register)
    {
        if (register > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(register), "Register number must be between 0 and 15.");
        }
    }
}
