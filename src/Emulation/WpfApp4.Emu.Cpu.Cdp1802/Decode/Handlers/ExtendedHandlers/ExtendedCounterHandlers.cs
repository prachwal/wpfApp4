namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Counter/timer and interrupt-mask instructions from the 68 extension group.</summary>
public static class ExtendedCounterHandlers
{
    /// <summary>LDC: loads the counter or its holding register from D.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Ldc(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.CounterHolding = state.D;
        if (!state.CounterRunning)
        {
            state.Counter = state.D;
            state.CounterInterrupt = false;
            state.ToggleQ = false;
        }

        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>GEC: copies the counter value to D.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Gec(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.D = state.Counter;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>STPC: stops the counter and clears its mode and prescaler.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Stpc(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.CounterMode = CounterTimerMode.Stopped;
        state.CounterPrescaler = 0;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>DTC: decrements the counter in software.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Dtc(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.Counter = unchecked((byte)(state.Counter - 1));
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>STM: starts timer mode clocked by TPA divided by 32.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Stm(CpuHost host, ref CpuState state, in CycleContext context) =>
        StartMode(host, ref state, CounterTimerMode.Timer);

    /// <summary>SCM1: starts event-counter mode clocked by EF1.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Scm1(CpuHost host, ref CpuState state, in CycleContext context) =>
        StartMode(host, ref state, CounterTimerMode.Event1);

    /// <summary>SCM2: starts event-counter mode clocked by EF2.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Scm2(CpuHost host, ref CpuState state, in CycleContext context) =>
        StartMode(host, ref state, CounterTimerMode.Event2);

    /// <summary>SPM1: starts pulse-width mode 1 gated by EF1.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Spm1(CpuHost host, ref CpuState state, in CycleContext context) =>
        StartMode(host, ref state, CounterTimerMode.PulseWidth1);

    /// <summary>SPM2: starts pulse-width mode 2 gated by EF2.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Spm2(CpuHost host, ref CpuState state, in CycleContext context) =>
        StartMode(host, ref state, CounterTimerMode.PulseWidth2);

    /// <summary>ETQ: enables counter-underflow toggling of Q.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Etq(CpuHost host, ref CpuState state, in CycleContext context)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.ToggleQ = true;
        host.ControlFlow.ContinueFetch(ref state);
    }

    /// <summary>XIE: enables the external interrupt.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Xie(CpuHost host, ref CpuState state, in CycleContext context) =>
        SetExternalInterrupt(host, ref state, enabled: true);

    /// <summary>XID: disables the external interrupt.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Xid(CpuHost host, ref CpuState state, in CycleContext context) =>
        SetExternalInterrupt(host, ref state, enabled: false);

    /// <summary>CIE: enables the counter interrupt.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Cie(CpuHost host, ref CpuState state, in CycleContext context) =>
        SetCounterInterrupt(host, ref state, enabled: true);

    /// <summary>CID: disables the counter interrupt without clearing its latch.</summary>
    /// <param name="host">The processor services.</param>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public static void Cid(CpuHost host, ref CpuState state, in CycleContext context) =>
        SetCounterInterrupt(host, ref state, enabled: false);

    private static void StartMode(CpuHost host, ref CpuState state, CounterTimerMode mode)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.CounterMode = mode;
        if (mode != CounterTimerMode.Timer)
        {
            state.CounterPrescaler = 0;
        }

        host.ControlFlow.ContinueFetch(ref state);
    }

    private static void SetExternalInterrupt(CpuHost host, ref CpuState state, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.ExternalInterruptEnable = enabled;
        host.ControlFlow.ContinueFetch(ref state);
    }

    private static void SetCounterInterrupt(CpuHost host, ref CpuState state, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(host);
        state.CounterInterruptEnable = enabled;
        host.ControlFlow.ContinueFetch(ref state);
    }
}
