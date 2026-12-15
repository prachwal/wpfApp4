namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Architectural and continuation state for the CDP1802 processor.</summary>
public sealed class CpuState
{
    internal const int RegisterCount = 16;

    /// <summary>Gets the sixteen 16-bit general-purpose registers.</summary>
    public ushort[] Registers { get; } = new ushort[RegisterCount];

    /// <summary>Gets or sets the data register.</summary>
    public byte D { get; set; }

    /// <summary>Gets or sets a value indicating whether the data flag is set.</summary>
    public bool DF { get; set; }

    /// <summary>Gets or sets the program-counter selector.</summary>
    public byte P { get; set; }

    /// <summary>Gets or sets the data-pointer selector.</summary>
    public byte X { get; set; }

    /// <summary>Gets or sets a value indicating whether interrupts are enabled.</summary>
    public bool IE { get; set; }

    /// <summary>Gets or sets a value indicating whether an interrupt is in progress.</summary>
    public bool I { get; set; }

    /// <summary>Gets or sets a value indicating whether a nested interrupt is latched.</summary>
    public bool N { get; set; }

    /// <summary>Gets or sets a value indicating whether the output latch Q is set.</summary>
    public bool Q { get; set; }

    /// <summary>Gets or sets the temporary register T used by MARK and branch instructions.</summary>
    public byte T { get; set; }

    /// <summary>Gets or sets the hardware mode latched at the last step.</summary>
    public CpuMode Mode { get; set; } = CpuMode.Run;

    /// <summary>Gets or sets the current machine cycle.</summary>
    public MachineCycle Cycle { get; set; } = MachineCycle.Init;

    /// <summary>Gets or sets the machine cycle that follows the current one.</summary>
    public MachineCycle NextCycle { get; set; } = MachineCycle.S0;

    /// <summary>Gets or sets the zero-based execution stage inside S1.</summary>
    public byte Stage { get; set; }

    /// <summary>Gets or sets the temporary high address byte of a multi-cycle instruction.</summary>
    public byte TempHigh { get; set; }

    /// <summary>Gets or sets the temporary low byte of a multi-stage extended instruction.</summary>
    public byte TempLow { get; set; }

    /// <summary>Gets or sets a value indicating whether the next S0 fetches an extension opcode.</summary>
    public bool ExtendedPrefixPending { get; set; }

    /// <summary>Gets or sets the counter value.</summary>
    public byte Counter { get; set; }

    /// <summary>Gets or sets the counter holding register.</summary>
    public byte CounterHolding { get; set; }

    /// <summary>Gets or sets the divide-by-32 prescaler value.</summary>
    public byte CounterPrescaler { get; set; }

    /// <summary>Gets or sets the counter/timer mode.</summary>
    public CounterTimerMode CounterMode { get; set; }

    /// <summary>Gets or sets a value indicating whether the counter interrupt is latched.</summary>
    public bool CounterInterrupt { get; set; }

    /// <summary>Gets or sets a value indicating whether the counter interrupt is enabled.</summary>
    public bool CounterInterruptEnable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the external interrupt is enabled.</summary>
    public bool ExternalInterruptEnable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether counter underflow toggles Q.</summary>
    public bool ToggleQ { get; set; }

    /// <summary>Gets a value indicating whether the counter is running.</summary>
    public bool CounterRunning => CounterMode != CounterTimerMode.Stopped;

    /// <summary>Gets or sets the accepted DMA direction for the next S2 cycle.</summary>
    public DmaDirection Dma { get; set; }

    /// <summary>Gets or sets the fetched opcode.</summary>
    public byte Opcode { get; set; }

    /// <summary>Gets or sets the fetched extension opcode, when a prefix is active.</summary>
    public byte ExtendedOpcode { get; set; }

    /// <summary>Gets or sets the pending trap diagnostic, if any.</summary>
    public TrapInfo? Trap { get; set; }

    /// <summary>Gets the pending trap opcode, if any.</summary>
    public byte? TrapOpcode => Trap?.Opcode;

    /// <summary>Gets or sets accumulated processor clocks.</summary>
    public long TotalClocks { get; set; }

    /// <summary>Gets or sets a value indicating whether the IDL instruction has halted instruction fetch.</summary>
    public bool IsIdle { get; set; }

    internal void CopyFrom(CpuState source)
    {
        source.Registers.CopyTo(Registers, 0);
        D = source.D;
        DF = source.DF;
        P = source.P;
        X = source.X;
        IE = source.IE;
        I = source.I;
        N = source.N;
        Q = source.Q;
        T = source.T;
        Cycle = source.Cycle;
        NextCycle = source.NextCycle;
        Mode = source.Mode;
        Stage = source.Stage;
        TempHigh = source.TempHigh;
        TempLow = source.TempLow;
        ExtendedPrefixPending = source.ExtendedPrefixPending;
        Counter = source.Counter;
        CounterHolding = source.CounterHolding;
        CounterPrescaler = source.CounterPrescaler;
        CounterMode = source.CounterMode;
        CounterInterrupt = source.CounterInterrupt;
        CounterInterruptEnable = source.CounterInterruptEnable;
        ExternalInterruptEnable = source.ExternalInterruptEnable;
        ToggleQ = source.ToggleQ;
        Dma = source.Dma;
        Opcode = source.Opcode;
        ExtendedOpcode = source.ExtendedOpcode;
        Trap = source.Trap;
        TotalClocks = source.TotalClocks;
        IsIdle = source.IsIdle;
    }

    internal void ResetExecution(CpuMode mode)
    {
        I = false;
        N = false;
        IE = true;
        Trap = null;
        IsIdle = false;
        Opcode = 0;
        ExtendedOpcode = 0;
        Mode = mode;
        Cycle = MachineCycle.Init;
        NextCycle = MachineCycle.S0;
        Stage = 0;
        TempHigh = 0;
        TempLow = 0;
        ExtendedPrefixPending = false;
        CounterPrescaler = 0;
        CounterMode = CounterTimerMode.Stopped;
        CounterInterrupt = false;
        CounterInterruptEnable = true;
        ExternalInterruptEnable = true;
        ToggleQ = false;
        Dma = DmaDirection.None;
    }
}
