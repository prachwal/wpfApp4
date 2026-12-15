namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Clock source and running state of the variant counter/timer.</summary>
public enum CounterTimerMode : byte
{
    /// <summary>The counter is stopped and its mode is cleared.</summary>
    Stopped,

    /// <summary>Timer mode clocked by TPA divided by 32.</summary>
    Timer,

    /// <summary>Event counter mode clocked by EF1 high-to-low transitions.</summary>
    Event1,

    /// <summary>Event counter mode clocked by EF2 high-to-low transitions.</summary>
    Event2,

    /// <summary>Pulse-width mode 1 gated by EF1.</summary>
    PulseWidth1,

    /// <summary>Pulse-width mode 2 gated by EF2.</summary>
    PulseWidth2,
}
