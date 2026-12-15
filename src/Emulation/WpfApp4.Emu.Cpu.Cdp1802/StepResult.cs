namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Value returned by one machine-cycle step.</summary>
public readonly record struct StepResult
{
    /// <summary>Initializes a new instance of the <see cref="StepResult"/> struct.</summary>
    /// <param name="status">The result status.</param>
    /// <param name="cycle">The cycle that was processed.</param>
    /// <param name="clocks">The number of clocks consumed.</param>
    /// <param name="opcode">The opcode held after the cycle (last fetched for Paused/Trapped).</param>
    public StepResult(StepStatus status, MachineCycle cycle, int clocks, byte opcode)
    {
        Status = status;
        Cycle = cycle;
        Clocks = clocks;
        Opcode = opcode;
    }

    /// <summary>Gets the result status.</summary>
    public StepStatus Status { get; }

    /// <summary>Gets the cycle that was processed.</summary>
    public MachineCycle Cycle { get; }

    /// <summary>Gets the number of clocks consumed.</summary>
    public int Clocks { get; }

    /// <summary>Gets the committed opcode after the cycle.</summary>
    public byte Opcode { get; }
}
