namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Short branches (0x30-0x3F) with page-relative targets.</summary>
public static class BranchHandlers
{
    /// <summary>BR: always branches.</summary>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Always() => For((state, host) => true);

    /// <summary>BQ / BNQ: branches on the Q latch.</summary>
    /// <param name="takenOnSet">Whether the branch is taken when Q is set.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnQ(bool takenOnSet) => For((state, host) => state.Q == takenOnSet);

    /// <summary>BZ / BNZ: branches on the zero value of D.</summary>
    /// <param name="takenOnZero">Whether the branch is taken when D is zero.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnZero(bool takenOnZero) => For((state, host) => (state.D == 0) == takenOnZero);

    /// <summary>BDF / BNF: branches on the data flag.</summary>
    /// <param name="takenOnSet">Whether the branch is taken when DF is set.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnDf(bool takenOnSet) => For((state, host) => state.DF == takenOnSet);

    /// <summary>B1-B4 / BN1-BN4: branches on an external flag input.</summary>
    /// <param name="index">The flag index, from 1 to 4.</param>
    /// <param name="takenOnSet">Whether the branch is taken when the input is asserted.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnExternalFlag(int index, bool takenOnSet) => index switch
    {
        1 => For((state, host) => host.Pins.Ef1 == takenOnSet),
        2 => For((state, host) => host.Pins.Ef2 == takenOnSet),
        3 => For((state, host) => host.Pins.Ef3 == takenOnSet),
        4 => For((state, host) => host.Pins.Ef4 == takenOnSet),
        _ => throw new ArgumentOutOfRangeException(nameof(index), "External flag index must be 1-4."),
    };

    /// <summary>SKP: skips the next byte without evaluating a condition.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Skip(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.ControlFlow.SkipBytes(ref state, 1);
        host.ControlFlow.ContinueFetch(ref state);
    }

    private static OpcodeHandler For(Func<CpuState, CpuHost, bool> taken) =>
        (CpuHost host, ref CpuState state, in CycleContext _) =>
        {
            var operandAddress = state.Registers[state.P];
            var operand = host.Memory.Read(operandAddress);
            state.Registers[state.P]++;
            if (taken(state, host))
            {
                host.ControlFlow.BranchTo(ref state, operand, operandAddress);
            }
            else
            {
                host.ControlFlow.ContinueFetch(ref state);
            }
        };
}
