namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>BCD arithmetic: DADD, DADI, DADC, DACI, DSM, DSMI, DSMB and DSBI.</summary>
public static class ExtendedDecimalHandlers
{
    /// <summary>DADD: adds M(R(X)) to D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dadd(CpuHost host, ref CpuState state, in CycleContext context) =>
        Execute(host, ref state, context, immediate: false, borrow: false);

    /// <summary>DADI: adds an immediate byte to D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dadi(CpuHost host, ref CpuState state, in CycleContext context) =>
        Execute(host, ref state, context, immediate: true, borrow: false);

    /// <summary>DADC: adds M(R(X)) and DF to D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dadc(CpuHost host, ref CpuState state, in CycleContext context) =>
        Execute(host, ref state, context, immediate: false, borrow: true);

    /// <summary>DACI: adds an immediate byte and DF to D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Daci(CpuHost host, ref CpuState state, in CycleContext context) =>
        Execute(host, ref state, context, immediate: true, borrow: true);

    /// <summary>DSM: subtracts M(R(X)) from D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dsm(CpuHost host, ref CpuState state, in CycleContext context) =>
        Subtract(host, ref state, context, immediate: false, borrow: false);

    /// <summary>DSMI: subtracts an immediate byte from D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dsmi(CpuHost host, ref CpuState state, in CycleContext context) =>
        Subtract(host, ref state, context, immediate: true, borrow: false);

    /// <summary>DSMB: subtracts M(R(X)) and borrow from D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dsmb(CpuHost host, ref CpuState state, in CycleContext context) =>
        Subtract(host, ref state, context, immediate: false, borrow: true);

    /// <summary>DSBI: subtracts an immediate byte and borrow from D in BCD.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dsbi(CpuHost host, ref CpuState state, in CycleContext context) =>
        Subtract(host, ref state, context, immediate: true, borrow: true);

    private static void Execute(
        CpuHost host,
        ref CpuState state,
        in CycleContext context,
        bool immediate,
        bool borrow)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (context.Stage == 0)
        {
            var left = state.D;
            var right = immediate ? host.MemoryAccess.ReadImmediate(ref state) : host.MemoryAccess.LoadX(ref state);
            var carryIn = borrow && state.DF;
            state.D = host.Alu.Add(left, right, carryIn, out var carry);
            state.DF = carry;
            state.TempLow = (byte)(((left & 0x0F) + (right & 0x0F) + (carryIn ? 1 : 0)) > 0x0F ? 1 : 0);
            host.ControlFlow.RequestSecondStage(ref state);
            return;
        }

        AdjustAdd(ref state);
        host.ControlFlow.ContinueFetch(ref state);
    }

    private static void Subtract(
        CpuHost host,
        ref CpuState state,
        in CycleContext context,
        bool immediate,
        bool borrow)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (context.Stage == 0)
        {
            var left = state.D;
            var right = immediate ? host.MemoryAccess.ReadImmediate(ref state) : host.MemoryAccess.LoadX(ref state);
            var borrowIn = borrow && !state.DF;
            state.D = host.Alu.Subtract(left, right, borrowIn, out var noBorrow);
            state.DF = noBorrow;
            state.TempLow = (byte)((left & 0x0F) < ((right & 0x0F) + (borrowIn ? 1 : 0)) ? 1 : 0);
            host.ControlFlow.RequestSecondStage(ref state);
            return;
        }

        AdjustSubtract(ref state);
        host.ControlFlow.ContinueFetch(ref state);
    }

    private static void AdjustAdd(ref CpuState state)
    {
        var carry = state.DF;
        var value = (int)state.D;
        if ((value & 0x0F) > 9 || state.TempLow != 0)
        {
            value += 0x06;
        }

        if ((value & 0xF0) > 0x90 || carry || value > byte.MaxValue)
        {
            value += 0x60;
        }

        state.DF = carry || value > byte.MaxValue;
        state.D = (byte)value;
    }

    private static void AdjustSubtract(ref CpuState state)
    {
        var borrow = !state.DF;
        var value = (int)state.D;
        if ((value & 0x0F) > 9 || state.TempLow != 0)
        {
            value -= 0x06;
        }

        if ((value & 0xF0) > 0x90 || borrow)
        {
            value -= 0x60;
        }

        state.D = (byte)value;
    }
}
