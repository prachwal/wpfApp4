namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Frozen table of 256 opcode handlers shared between processor instances.</summary>
public sealed class OpcodeRegistry
{
    private readonly OpcodeHandler[] handlers;

    internal OpcodeRegistry(OpcodeHandler[] handlers, string signature, ExtendedOpcodeRegistry? extended)
    {
        this.handlers = handlers;
        Signature = signature;
        Extended = extended;
    }

    /// <summary>Gets the number of primary opcode entries.</summary>
    public int Length => handlers.Length;

    /// <summary>Gets the signature of the configuration that produced this registry.</summary>
    public string Signature { get; }

    /// <summary>Gets the optional extension registry for the 0x68 prefix.</summary>
    public ExtendedOpcodeRegistry? Extended { get; }

    /// <summary>Gets the handler for an opcode.</summary>
    /// <param name="opcode">The primary opcode.</param>
    /// <returns>The registered handler, or the undefined sentinel.</returns>
    public OpcodeHandler HandlerFor(byte opcode) => handlers[opcode];

    /// <summary>Determines whether an opcode has a real implementation.</summary>
    /// <param name="opcode">The primary opcode.</param>
    /// <returns><see langword="true"/> when the entry is implemented.</returns>
    public bool IsDefined(byte opcode) => handlers[opcode] != UndefinedHandler.Instance;
}
