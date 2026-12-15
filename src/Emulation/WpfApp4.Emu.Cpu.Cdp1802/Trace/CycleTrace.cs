namespace WpfApp4.Emu.Cpu.Cdp1802.Trace;

/// <summary>Immutable cycle trace with its model and timing profile metadata.</summary>
public sealed class CycleTrace
{
    /// <summary>Initializes a new instance of the <see cref="CycleTrace"/> class.</summary>
    /// <param name="model">The processor model.</param>
    /// <param name="profile">The timing profile signature.</param>
    /// <param name="entries">The committed entries, copied by the constructor.</param>
    /// <param name="clocks">The accumulated clocks.</param>
    public CycleTrace(string model, string profile, IReadOnlyList<TraceEntry> entries, long clocks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile);
        ArgumentNullException.ThrowIfNull(entries);
        Model = model;
        Profile = profile;
        Entries = entries.ToArray();
        Clocks = clocks;
    }

    /// <summary>Gets the processor model.</summary>
    public string Model { get; }

    /// <summary>Gets the timing profile signature.</summary>
    public string Profile { get; }

    /// <summary>Gets the committed cycles.</summary>
    public ReadOnlyMemory<TraceEntry> Entries { get; }

    /// <summary>Gets the accumulated clocks.</summary>
    public long Clocks { get; }
}
