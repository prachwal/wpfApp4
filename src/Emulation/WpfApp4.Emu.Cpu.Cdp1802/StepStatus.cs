namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Outcome of a processor cycle.</summary>
public enum StepStatus : byte
{
    /// <summary>A cycle completed.</summary>
    Executed,

    /// <summary>The next cycle was not started because the budget was insufficient.</summary>
    BudgetExhausted,

    /// <summary>The processor is paused.</summary>
    Paused,

    /// <summary>The processor is held in hardware reset.</summary>
    Reset,

    /// <summary>An unsupported opcode was fetched.</summary>
    Trapped,
}
