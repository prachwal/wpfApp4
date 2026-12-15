namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Diagnostic description of an instruction that could not be executed.</summary>
public sealed class TrapInfo
{
    /// <summary>Initializes a new instance of the <see cref="TrapInfo"/> class.</summary>
    /// <param name="model">The processor model.</param>
    /// <param name="address">The address of the trapped instruction.</param>
    /// <param name="opcode">The trapped opcode.</param>
    public TrapInfo(string model, ushort address, byte opcode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        Model = model;
        Address = address;
        Opcode = opcode;
    }

    /// <summary>Gets the processor model.</summary>
    public string Model { get; }

    /// <summary>Gets the address of the trapped instruction.</summary>
    public ushort Address { get; }

    /// <summary>Gets the trapped opcode.</summary>
    public byte Opcode { get; }
}
