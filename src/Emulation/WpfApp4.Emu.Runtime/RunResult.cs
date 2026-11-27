namespace WpfApp4.Emu.Runtime;

public enum StopReason
{
    BudgetReached,
    Halted,
    Cancelled,
    BreakpointHit,
    StoppedByTrap
}

public readonly record struct RunResult(long CyclesExecuted, StopReason Reason);
