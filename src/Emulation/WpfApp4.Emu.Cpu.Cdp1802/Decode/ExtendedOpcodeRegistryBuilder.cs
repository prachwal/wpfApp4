namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Builds a frozen <see cref="ExtendedOpcodeRegistry"/>.</summary>
public sealed class ExtendedOpcodeRegistryBuilder
{
    private readonly OpcodeHandler[] handlers = new OpcodeHandler[256];
    private bool finished;

    private ExtendedOpcodeRegistryBuilder()
    {
        Array.Fill(handlers, UndefinedHandler.Instance);
    }

    /// <summary>Gets a value indicating whether the last factory call failed.</summary>
    public bool IsInvalid { get; private set; }

    /// <summary>Creates a builder whose entries are all undefined.</summary>
    /// <returns>The empty builder.</returns>
    public static ExtendedOpcodeRegistryBuilder Empty() => new();

    /// <summary>Creates a builder seeded from a frozen extension registry.</summary>
    /// <param name="parent">The registry whose resolved entries are copied.</param>
    /// <returns>The inheriting builder.</returns>
    public static ExtendedOpcodeRegistryBuilder Inherit(ExtendedOpcodeRegistry parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var builder = new ExtendedOpcodeRegistryBuilder();
        for (var opcode = 0; opcode < builder.handlers.Length; opcode++)
        {
            builder.handlers[opcode] = parent.HandlerFor((byte)opcode);
        }

        return builder;
    }

    /// <summary>Replaces a single extension entry.</summary>
    /// <param name="opcode">The second byte following the prefix.</param>
    /// <param name="handler">The handler to register.</param>
    /// <returns>This builder, for chaining.</returns>
    public ExtendedOpcodeRegistryBuilder Register(byte opcode, OpcodeHandler handler)
    {
        EnsureUsable();
        handlers[opcode] = handler ?? throw new ArgumentNullException(nameof(handler));
        return this;
    }

    /// <summary>Restores an extension entry to the undefined sentinel.</summary>
    /// <param name="opcode">The second byte following the prefix.</param>
    /// <returns>This builder, for chaining.</returns>
    public ExtendedOpcodeRegistryBuilder Remove(byte opcode)
    {
        EnsureUsable();
        handlers[opcode] = UndefinedHandler.Instance;
        return this;
    }

    /// <summary>Registers a group of sixteen extension opcodes.</summary>
    /// <param name="group">The high nibble, from 0 to 15.</param>
    /// <param name="factoryForN">The factory receiving the low nibble.</param>
    /// <returns>This builder, for chaining.</returns>
    public ExtendedOpcodeRegistryBuilder RegisterGroup(byte group, Func<byte, OpcodeHandler> factoryForN)
    {
        EnsureUsable();
        if (group > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(group), "Group must be between 0 and 15.");
        }

        ArgumentNullException.ThrowIfNull(factoryForN);
        try
        {
            for (var n = 0; n <= 0x0F; n++)
            {
                handlers[(group << 4) | n] = Resolve(factoryForN, (byte)n);
            }
        }
        catch
        {
            IsInvalid = true;
            throw;
        }

        return this;
    }

    /// <summary>Registers an inclusive range of extension opcodes.</summary>
    /// <param name="first">The first extension opcode.</param>
    /// <param name="last">The last extension opcode.</param>
    /// <param name="factory">The factory receiving the full opcode.</param>
    /// <returns>This builder, for chaining.</returns>
    public ExtendedOpcodeRegistryBuilder RegisterRange(byte first, byte last, Func<byte, OpcodeHandler> factory)
    {
        EnsureUsable();
        if (first > last)
        {
            throw new ArgumentOutOfRangeException(nameof(first), "Range start must not exceed its end.");
        }

        ArgumentNullException.ThrowIfNull(factory);
        try
        {
            for (var opcode = (int)first; opcode <= last; opcode++)
            {
                handlers[opcode] = Resolve(factory, (byte)opcode);
            }
        }
        catch
        {
            IsInvalid = true;
            throw;
        }

        return this;
    }

    /// <summary>Restores a whole extension group to the undefined sentinel.</summary>
    /// <param name="group">The high nibble, from 0 to 15.</param>
    /// <returns>This builder, for chaining.</returns>
    public ExtendedOpcodeRegistryBuilder RemoveGroup(byte group)
    {
        EnsureUsable();
        if (group > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(group), "Group must be between 0 and 15.");
        }

        for (var n = 0; n <= 0x0F; n++)
        {
            handlers[(group << 4) | n] = UndefinedHandler.Instance;
        }

        return this;
    }

    /// <summary>Validates the configuration and produces the frozen registry.</summary>
    /// <returns>The frozen registry with a signature derived from its resolved entries.</returns>
    public ExtendedOpcodeRegistry Finish()
    {
        EnsureUsable();
        finished = true;
        var frozen = (OpcodeHandler[])handlers.Clone();
        return new ExtendedOpcodeRegistry(frozen, RegistrySignature.Compute(frozen));
    }

    private static OpcodeHandler Resolve(Func<byte, OpcodeHandler> factory, byte argument) =>
        factory(argument) ?? throw new ArgumentException("Handler factory returned null.", nameof(factory));

    private void EnsureUsable()
    {
        if (finished)
        {
            throw new InvalidOperationException("The extension registry builder can no longer be modified.");
        }
    }
}
