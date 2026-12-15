namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Outcome of a <see cref="Cpu.Run"/> call.</summary>
public readonly struct RunResult
{
    /// <summary>Initializes a new instance of the <see cref="RunResult"/> struct.</summary>
    /// <param name="status">The reason execution stopped.</param>
    /// <param name="clocks">The number of clocks actually consumed.</param>
    public RunResult(StepStatus status, long clocks)
    {
        Status = status;
        Clocks = clocks;
    }

    /// <summary>Gets the reason execution stopped.</summary>
    public StepStatus Status { get; }

    /// <summary>Gets the number of clocks actually consumed.</summary>
    public long Clocks { get; }
}
