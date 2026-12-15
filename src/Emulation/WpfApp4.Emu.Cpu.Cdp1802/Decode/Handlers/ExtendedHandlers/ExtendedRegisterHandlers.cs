namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Extended register transfers: RLDI, RLXA, RSXD, DBNZ, RNX and DSAV.</summary>
public static class ExtendedRegisterHandlers
{
    /// <summary>RLDI: loads a 16-bit immediate into R(N) in three S1 stages.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Rldi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var register = RegisterNumber(state);
        switch (context.Stage)
        {
            case 0:
                state.TempHigh = host.MemoryAccess.ReadImmediate(ref state);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 1:
                state.TempLow = host.MemoryAccess.ReadImmediate(ref state);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                state.Registers[register] = (ushort)((state.TempHigh << 8) | state.TempLow);
                host.ControlFlow.ContinueFetch(ref state);
                return;
        }
    }

    /// <summary>RLXA: loads R(N) through the R(X) stack pointer and advances R(X).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Rlxa(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var register = RegisterNumber(state);
        switch (context.Stage)
        {
            case 0:
                state.TempHigh = host.MemoryAccess.LoadXAndIncrement(ref state);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 1:
                state.TempLow = host.MemoryAccess.LoadXAndIncrement(ref state);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                state.Registers[register] = (ushort)((state.TempHigh << 8) | state.TempLow);
                host.ControlFlow.ContinueFetch(ref state);
                return;
        }
    }

    /// <summary>RSXD: pushes R(N) through the R(X) stack pointer and decrements R(X).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Rsxd(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var register = RegisterNumber(state);
        switch (context.Stage)
        {
            case 0:
                state.TempLow = (byte)(state.Registers[register] & 0xFF);
                state.TempHigh = (byte)(state.Registers[register] >> 8);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 1:
                host.Memory.Write(state.Registers[state.X], state.TempLow);
                state.Registers[state.X]--;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                host.Memory.Write(state.Registers[state.X], state.TempHigh);
                state.Registers[state.X]--;
                host.ControlFlow.ContinueFetch(ref state);
                return;
        }
    }

    /// <summary>DBNZ: decrements R(N) and long-branches when it is not zero.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dbnz(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var register = RegisterNumber(state);
        switch (context.Stage)
        {
            case 0:
                state.Registers[register]--;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 1:
                state.TempHigh = host.MemoryAccess.ReadImmediate(ref state);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                if (state.Registers[register] != 0)
                {
                    var low = host.MemoryAccess.ReadImmediate(ref state);
                    host.ControlFlow.SetPC(ref state, (ushort)((state.TempHigh << 8) | low));
                }
                else
                {
                    host.ControlFlow.SkipBytes(ref state, 1);
                    host.ControlFlow.ContinueFetch(ref state);
                }

                return;
        }
    }

    /// <summary>RNX: copies R(N) to R(X).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Rnx(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (context.Stage == 0)
        {
            host.ControlFlow.RequestSecondStage(ref state);
            return;
        }

        state.Registers[state.X] = state.Registers[RegisterNumber(state)];
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>DSAV: saves T, D and D shifted right through carry on the R(X) stack.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dsav(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        switch (context.Stage)
        {
            case 0:
                state.Registers[state.X]--;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 1:
                host.Memory.Write(state.Registers[state.X], state.T);
                state.Registers[state.X]--;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 2:
                host.Memory.Write(state.Registers[state.X], state.D);
                state.Registers[state.X]--;
                state.D = host.Alu.ShiftRight(state.D, state.DF, out var carry);
                state.DF = carry;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                host.Memory.Write(state.Registers[state.X], state.D);
                host.ControlFlow.ContinueFetch(ref state);
                return;
        }
    }

    private static byte RegisterNumber(in CpuState state) => (byte)(state.ExtendedOpcode & 0x0F);
}
