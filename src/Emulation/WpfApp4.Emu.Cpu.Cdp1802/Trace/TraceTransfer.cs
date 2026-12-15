namespace WpfApp4.Emu.Cpu.Cdp1802.Trace;

/// <summary>Single bus transfer observed during a machine cycle.</summary>
public readonly struct TraceTransfer
{
    /// <summary>Initializes a new instance of the <see cref="TraceTransfer"/> struct.</summary>
    /// <param name="kind">The transfer direction.</param>
    /// <param name="address">The 16-bit address, or the port number for port transfers.</param>
    /// <param name="value">The transferred byte.</param>
    public TraceTransfer(TraceTransferKind kind, ushort address, byte value)
    {
        Kind = kind;
        Address = address;
        Value = value;
    }

    /// <summary>Gets the transfer direction.</summary>
    public TraceTransferKind Kind { get; }

    /// <summary>Gets the 16-bit address.</summary>
    public ushort Address { get; }

    /// <summary>Gets the transferred byte.</summary>
    public byte Value { get; }
}
