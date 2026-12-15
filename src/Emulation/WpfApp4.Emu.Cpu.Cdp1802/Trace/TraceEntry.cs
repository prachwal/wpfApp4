namespace WpfApp4.Emu.Cpu.Cdp1802.Trace;

/// <summary>Immutable record of one committed machine cycle.</summary>
public sealed class TraceEntry
{
    /// <summary>Initializes a new instance of the <see cref="TraceEntry"/> class.</summary>
    /// <param name="index">The zero-based cycle index.</param>
    /// <param name="status">The cycle outcome.</param>
    /// <param name="cycle">The machine cycle.</param>
    /// <param name="opcode">The opcode reported for the cycle.</param>
    /// <param name="stage">The execution stage inside S1.</param>
    /// <param name="clocksBefore">Accumulated clocks before the cycle.</param>
    /// <param name="clocksAfter">Accumulated clocks after the cycle.</param>
    /// <param name="transfers">Memory transfers, copied by the constructor.</param>
    public TraceEntry(
        int index,
        StepStatus status,
        MachineCycle cycle,
        byte opcode,
        byte stage,
        long clocksBefore,
        long clocksAfter,
        IReadOnlyList<TraceTransfer> transfers)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        Index = index;
        Status = status;
        Cycle = cycle;
        Opcode = opcode;
        Stage = stage;
        ClocksBefore = clocksBefore;
        ClocksAfter = clocksAfter;
        Transfers = transfers.ToArray();
    }

    /// <summary>Gets the zero-based cycle index.</summary>
    public int Index { get; }

    /// <summary>Gets the cycle outcome.</summary>
    public StepStatus Status { get; }

    /// <summary>Gets the machine cycle.</summary>
    public MachineCycle Cycle { get; }

    /// <summary>Gets the opcode reported for the cycle.</summary>
    public byte Opcode { get; }

    /// <summary>Gets the execution stage inside S1.</summary>
    public byte Stage { get; }

    /// <summary>Gets accumulated clocks before the cycle.</summary>
    public long ClocksBefore { get; }

    /// <summary>Gets accumulated clocks after the cycle.</summary>
    public long ClocksAfter { get; }

    /// <summary>Gets the ordered memory transfers of this cycle.</summary>
    public ReadOnlyMemory<TraceTransfer> Transfers { get; }
}
