namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Arithmetic handlers: ADD/ADCI/ADI, SD/SDB/SDI, SM/SMB/SMI.</summary>
public static class ArithmeticHandlers
{
    /// <summary>ADD: D + M(R[X]).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Add(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.LoadX(ref state);
        state.D = host.Alu.Add(state.D, operand, false, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>ADC: D + M(R[X]) + DF.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Adc(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.LoadX(ref state);
        state.D = host.Alu.Add(state.D, operand, state.DF, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>ADI: D + immediate.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Adi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.D = host.Alu.Add(state.D, operand, false, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>ADCI: D + immediate + DF.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Adci(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.D = host.Alu.Add(state.D, operand, state.DF, out var carry);
        state.DF = carry;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SD: M(R[X]) - D.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sd(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.LoadX(ref state);
        state.D = host.Alu.Subtract(operand, state.D, false, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SDB: M(R[X]) - D - (1 - DF).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sdb(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.LoadX(ref state);
        state.D = host.Alu.Subtract(operand, state.D, !state.DF, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SDI: immediate - D.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sdi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.D = host.Alu.Subtract(operand, state.D, false, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SDBI: immediate - D - (1 - DF).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sdbi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.D = host.Alu.Subtract(operand, state.D, !state.DF, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SM: D - M(R[X]).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Sm(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.LoadX(ref state);
        state.D = host.Alu.Subtract(state.D, operand, false, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SMB: D - M(R[X]) - (1 - DF).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Smb(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.LoadX(ref state);
        state.D = host.Alu.Subtract(state.D, operand, !state.DF, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SMI: D - immediate.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Smi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.D = host.Alu.Subtract(state.D, operand, false, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>SMBI: D - immediate - (1 - DF).</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Smbi(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        var operand = host.MemoryAccess.ReadImmediate(ref state);
        state.D = host.Alu.Subtract(state.D, operand, !state.DF, out var noBorrow);
        state.DF = noBorrow;
        host.ControlFlow.ContinueFetch(ref state);
    }
}
