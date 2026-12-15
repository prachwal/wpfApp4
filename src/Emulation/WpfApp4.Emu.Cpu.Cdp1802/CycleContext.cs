namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Immutable description of the cycle being dispatched.</summary>
public readonly record struct CycleContext
{
    /// <summary>Initializes a new instance of the <see cref="CycleContext"/> struct.</summary>
    /// <param name="cycle">The machine-cycle state.</param>
    /// <param name="opcode">The current opcode.</param>
    /// <param name="clocks">The cycle duration in clocks.</param>
    /// <param name="stage">The zero-based execution stage inside S1.</param>
    public CycleContext(MachineCycle cycle, byte opcode, int clocks, byte stage)
    {
        Cycle = cycle;
        Opcode = opcode;
        Clocks = clocks;
        Stage = stage;
    }

    /// <summary>Gets the machine-cycle state.</summary>
    public MachineCycle Cycle { get; }

    /// <summary>Gets the current opcode.</summary>
    public byte Opcode { get; }

    /// <summary>Gets the cycle duration in clocks.</summary>
    public int Clocks { get; }

    /// <summary>Gets the zero-based execution stage inside S1.</summary>
    public byte Stage { get; }
}
