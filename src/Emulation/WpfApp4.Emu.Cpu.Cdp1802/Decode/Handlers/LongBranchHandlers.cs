namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Long branches (three bytes, 24T) spanning two S1 stages.</summary>
public static class LongBranchHandlers
{
    /// <summary>LBR: always jumps to the two-byte address.</summary>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Always() => For((state, host) => true);

    /// <summary>LBQ / LBNQ: long branch on the Q latch.</summary>
    /// <param name="takenOnSet">Whether the branch is taken when Q is set.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnQ(bool takenOnSet) => For((state, host) => state.Q == takenOnSet);

    /// <summary>LBZ / LBNZ: long branch on the zero value of D.</summary>
    /// <param name="takenOnZero">Whether the branch is taken when D is zero.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnZero(bool takenOnZero) => For((state, host) => (state.D == 0) == takenOnZero);

    /// <summary>LBDF / LBNF: long branch on the data flag.</summary>
    /// <param name="takenOnSet">Whether the branch is taken when DF is set.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnDf(bool takenOnSet) => For((state, host) => state.DF == takenOnSet);

    private static OpcodeHandler For(Func<CpuState, CpuHost, bool> taken) =>
        (CpuHost host, ref CpuState state, in CycleContext context) =>
        {
            if (context.Stage == 0)
            {
                state.TempHigh = host.Memory.Read(state.Registers[state.P]);
                state.Registers[state.P]++;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            }

            var low = host.Memory.Read(state.Registers[state.P]);
            state.Registers[state.P]++;
            if (taken(state, host))
            {
                host.ControlFlow.SetPC(ref state, (ushort)((state.TempHigh << 8) | low));
            }
            else
            {
                host.ControlFlow.ContinueFetch(ref state);
            }
        };
}
