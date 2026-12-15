namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Frozen table of handlers for the opcodes that follow the extension prefix.</summary>
public sealed class ExtendedOpcodeRegistry
{
    private readonly OpcodeHandler[] handlers;

    internal ExtendedOpcodeRegistry(OpcodeHandler[] handlers, string signature)
    {
        this.handlers = handlers;
        Signature = signature;
    }

    /// <summary>Gets the number of extension entries.</summary>
    public int Length => handlers.Length;

    /// <summary>Gets the signature of the configuration that produced this registry.</summary>
    public string Signature { get; }

    /// <summary>Gets the handler for an extension opcode.</summary>
    /// <param name="opcode">The second byte following the prefix.</param>
    /// <returns>The registered handler, or the undefined sentinel.</returns>
    public OpcodeHandler HandlerFor(byte opcode) => handlers[opcode];

    /// <summary>Determines whether an extension opcode has a real implementation.</summary>
    /// <param name="opcode">The second byte following the prefix.</param>
    /// <returns><see langword="true"/> when the entry is implemented.</returns>
    public bool IsDefined(byte opcode) => handlers[opcode] != UndefinedHandler.Instance;
}
