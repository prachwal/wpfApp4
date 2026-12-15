namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Cycle-driven counter/timer for the CDP1804AC, CDP1805AC and CDP1806AC variants.</summary>
public sealed class CounterTimerComponent : ICpuComponent
{
    private CpuHost? attachedHost;
    private CounterTimerMode lastMode;
    private bool lastEf1;
    private bool lastEf2;

    /// <summary>Gets the attached host, if any.</summary>
    public CpuHost? Host => attachedHost;

    /// <summary>Attaches the component to its owning CPU host.</summary>
    /// <param name="host">The host that provides processor services.</param>
    public void Attach(CpuHost host)
    {
        if (attachedHost is not null)
        {
            throw new InvalidOperationException("The component is already attached to a host.");
        }

        attachedHost = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Resets component-local edge history.</summary>
    public void Reset()
    {
        lastMode = CounterTimerMode.Stopped;
        lastEf1 = attachedHost?.Pins.Ef1 ?? false;
        lastEf2 = attachedHost?.Pins.Ef2 ?? false;
    }

    /// <summary>Advances only event-counter inputs while the processor is paused.</summary>
    /// <param name="state">The processor state to update.</param>
    public void AdvancePaused(ref CpuState state)
    {
        var host = RequireHost();
        if (!host.Variant.HasTimer
            || state.CounterMode is not (CounterTimerMode.Event1 or CounterTimerMode.Event2))
        {
            lastEf1 = host.Pins.Ef1;
            lastEf2 = host.Pins.Ef2;
            return;
        }

        if (state.CounterMode != lastMode)
        {
            lastMode = state.CounterMode;
            lastEf1 = host.Pins.Ef1;
            lastEf2 = host.Pins.Ef2;
            return;
        }

        if (state.CounterMode == CounterTimerMode.Event1 && lastEf1 && !host.Pins.Ef1)
        {
            Decrement(ref state, host);
        }
        else if (state.CounterMode == CounterTimerMode.Event2 && lastEf2 && !host.Pins.Ef2)
        {
            Decrement(ref state, host);
        }

        lastEf1 = host.Pins.Ef1;
        lastEf2 = host.Pins.Ef2;
    }

    /// <summary>Advances the counter/timer for the current machine cycle.</summary>
    /// <param name="state">The processor state to update.</param>
    /// <param name="context">The current cycle context.</param>
    public void ExecuteCycle(ref CpuState state, in CycleContext context)
    {
        var host = RequireHost();
        if (!host.Variant.HasTimer || !CpuModeResolver.IsRunMode(state.Mode))
        {
            return;
        }

        var ef1 = host.Pins.Ef1;
        var ef2 = host.Pins.Ef2;
        if (state.CounterMode != lastMode)
        {
            lastMode = state.CounterMode;
            lastEf1 = ef1;
            lastEf2 = ef2;
            return;
        }

        switch (state.CounterMode)
        {
            case CounterTimerMode.Timer:
                if (!state.IsIdle)
                {
                    TickPrescaler(ref state, host);
                }

                break;
            case CounterTimerMode.Event1:
                if (lastEf1 && !ef1)
                {
                    Decrement(ref state, host);
                }

                break;
            case CounterTimerMode.Event2:
                if (lastEf2 && !ef2)
                {
                    Decrement(ref state, host);
                }

                break;
            case CounterTimerMode.PulseWidth1:
                Pulse(ref state, host, ef1, rising: !lastEf1 && ef1);
                break;
            case CounterTimerMode.PulseWidth2:
                Pulse(ref state, host, ef2, rising: !lastEf2 && ef2);
                break;
            default:
                break;
        }

        lastEf1 = ef1;
        lastEf2 = ef2;
    }

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    public void OnSignal(CpuSignal signal)
    {
        if (signal == CpuSignal.Reset)
        {
            Reset();
        }
    }

    private static void TickPrescaler(ref CpuState state, CpuHost host)
    {
        state.CounterPrescaler++;
        if (state.CounterPrescaler < 32)
        {
            return;
        }

        state.CounterPrescaler = 0;
        Decrement(ref state, host);
    }

    private static void Pulse(ref CpuState state, CpuHost host, bool gateHigh, bool rising)
    {
        if (rising)
        {
            state.CounterMode = CounterTimerMode.Stopped;
            state.CounterInterrupt = true;
            return;
        }

        if (!gateHigh && !state.IsIdle)
        {
            Decrement(ref state, host);
        }
    }

    private static void Decrement(ref CpuState state, CpuHost host)
    {
        var previous = state.Counter;
        state.Counter = unchecked((byte)(previous - 1));
        if (previous != 1)
        {
            return;
        }

        state.Counter = state.CounterHolding;
        state.CounterInterrupt = true;
        if (!state.ToggleQ)
        {
            return;
        }

        state.Q = !state.Q;
        host.QOutput?.OnQChanged(state.Q);
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
