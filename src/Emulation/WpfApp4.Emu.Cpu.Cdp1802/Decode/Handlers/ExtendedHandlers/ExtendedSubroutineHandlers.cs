namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Standard call and return instructions SCAL and SRET.</summary>
public static class ExtendedSubroutineHandlers
{
    /// <summary>SCAL: saves R(N) on the stack, stores the return PC in R(N) and calls the immediate address.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Scal(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var register = (byte)(state.ExtendedOpcode & 0x0F);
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
            case 2:
                host.Memory.Write(state.Registers[state.X], state.TempHigh);
                state.Registers[state.X]--;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 3:
                state.TempLow = (byte)(state.Registers[state.P] & 0xFF);
                state.TempHigh = (byte)(state.Registers[state.P] >> 8);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 4:
                state.Registers[register] = (ushort)((state.TempHigh << 8) | state.TempLow);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 5:
                state.TempHigh = host.Memory.Read(state.Registers[register]);
                state.Registers[register]++;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 6:
                state.TempLow = state.TempHigh;
                state.TempHigh = host.Memory.Read(state.Registers[register]);
                state.Registers[register]++;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                state.Registers[state.P] = (ushort)((state.TempLow << 8) | state.TempHigh);
                host.ControlFlow.ContinueFetch(ref state);
                return;
        }
    }

    /// <summary>SRET: restores the program counter from R(N) and pops R(N) from the stack.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sret(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var register = (byte)(state.ExtendedOpcode & 0x0F);
        switch (context.Stage)
        {
            case 0:
                state.TempLow = (byte)(state.Registers[register] & 0xFF);
                state.TempHigh = (byte)(state.Registers[register] >> 8);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 1:
                state.Registers[state.X]++;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 2:
                state.Registers[state.P] = (ushort)((state.TempHigh << 8) | state.TempLow);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 3:
                state.TempHigh = host.Memory.Read(state.Registers[state.X]);
                state.Registers[state.X]++;
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            case 4:
                state.TempLow = state.TempHigh;
                state.TempHigh = host.Memory.Read(state.Registers[state.X]);
                host.ControlFlow.RequestSecondStage(ref state);
                return;
            default:
                state.Registers[register] = (ushort)((state.TempLow << 8) | state.TempHigh);
                host.ControlFlow.ContinueFetch(ref state);
                return;
        }
    }
}
