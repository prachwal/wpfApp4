namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Long skips and NOP (0xC4-0xCC, 24T, one byte).</summary>
public static class LongSkipHandlers
{
    /// <summary>Gets the NOP handler, which consumes three cycles without changing the program counter.</summary>
    public static OpcodeHandler Nop { get; } = For((state, host) => false);

    /// <summary>LSKP: always skips two bytes.</summary>
    /// <returns>The handler.</returns>
    public static OpcodeHandler Lskp() => For((state, host) => true);

    /// <summary>LSNQ / LSQ: long skip on the Q latch.</summary>
    /// <param name="skipOnSet">Whether the skip happens when Q is set.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnQ(bool skipOnSet) => For((state, host) => state.Q == skipOnSet);

    /// <summary>LSNZ / LSZ: long skip on the zero value of D.</summary>
    /// <param name="skipOnZero">Whether the skip happens when D is zero.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnZero(bool skipOnZero) => For((state, host) => (state.D == 0) == skipOnZero);

    /// <summary>LSNF / LSDF: long skip on the data flag.</summary>
    /// <param name="skipOnSet">Whether the skip happens when DF is set.</param>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnDf(bool skipOnSet) => For((state, host) => state.DF == skipOnSet);

    /// <summary>LSIE: long skip when interrupts are enabled.</summary>
    /// <returns>The handler.</returns>
    public static OpcodeHandler OnInterruptEnabled() => For((state, host) => state.IE);

    private static OpcodeHandler For(Func<CpuState, CpuHost, bool> skip) =>
        (CpuHost host, ref CpuState state, in CycleContext context) =>
        {
            if (context.Stage == 0)
            {
                if (skip(state, host))
                {
                    host.ControlFlow.SkipBytes(ref state, 2);
                }

                host.ControlFlow.RequestSecondStage(ref state);
                return;
            }

            host.ControlFlow.ContinueFetch(ref state);
        };
}
