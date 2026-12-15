namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Builds a frozen <see cref="OpcodeRegistry"/> with last-write-wins semantics.</summary>
public sealed class OpcodeRegistryBuilder
{
    private readonly OpcodeHandler[] handlers = new OpcodeHandler[256];
    private ExtendedOpcodeRegistry? extended;
    private bool finished;
    private bool invalid;

    private OpcodeRegistryBuilder()
    {
        Array.Fill(handlers, UndefinedHandler.Instance);
    }

    /// <summary>Creates a builder whose entries are all undefined.</summary>
    /// <returns>The empty builder.</returns>
    public static OpcodeRegistryBuilder Empty() => new();

    /// <summary>Creates a builder seeded from a finished registry.</summary>
    /// <param name="parent">The registry whose resolved entries are copied.</param>
    /// <returns>The inheriting builder.</returns>
    public static OpcodeRegistryBuilder Inherit(OpcodeRegistry parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var builder = new OpcodeRegistryBuilder();
        for (var opcode = 0; opcode < builder.handlers.Length; opcode++)
        {
            builder.handlers[opcode] = parent.HandlerFor((byte)opcode);
        }

        builder.extended = parent.Extended;
        return builder;
    }

    /// <summary>Replaces a single entry.</summary>
    /// <param name="opcode">The primary opcode.</param>
    /// <param name="handler">The handler to register.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder Register(byte opcode, OpcodeHandler handler)
    {
        EnsureUsable();
        handlers[opcode] = handler ?? throw new ArgumentNullException(nameof(handler));
        return this;
    }

    /// <summary>Restores an entry to the undefined sentinel.</summary>
    /// <param name="opcode">The primary opcode.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder Remove(byte opcode)
    {
        EnsureUsable();
        handlers[opcode] = UndefinedHandler.Instance;
        return this;
    }

    /// <summary>Registers a group of sixteen opcodes sharing a high nibble.</summary>
    /// <param name="group">The high nibble, from 0 to 15.</param>
    /// <param name="factoryForN">The factory receiving the low nibble.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder RegisterGroup(byte group, Func<byte, OpcodeHandler> factoryForN)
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
                var opcode = (byte)((group << 4) | n);
                handlers[opcode] = Resolve(factoryForN, (byte)n);
            }
        }
        catch
        {
            invalid = true;
            throw;
        }

        return this;
    }

    /// <summary>Registers an inclusive range of opcodes.</summary>
    /// <param name="first">The first opcode of the range.</param>
    /// <param name="last">The last opcode of the range.</param>
    /// <param name="factory">The factory receiving the full opcode.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder RegisterRange(byte first, byte last, Func<byte, OpcodeHandler> factory)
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
            invalid = true;
            throw;
        }

        return this;
    }

    /// <summary>Restores a whole group to the undefined sentinel.</summary>
    /// <param name="group">The high nibble, from 0 to 15.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder RemoveGroup(byte group)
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

    /// <summary>Configures the extension registry used after the prefix.</summary>
    /// <param name="configure">The extension builder callback.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder WithExtendedRegistry(Action<ExtendedOpcodeRegistryBuilder> configure)
    {
        EnsureUsable();
        ArgumentNullException.ThrowIfNull(configure);
        var builder = extended is null
            ? ExtendedOpcodeRegistryBuilder.Empty()
            : ExtendedOpcodeRegistryBuilder.Inherit(extended);
        try
        {
            configure(builder);
        }
        catch
        {
            invalid = true;
            throw;
        }

        if (builder.IsInvalid)
        {
            invalid = true;
            throw new InvalidOperationException("The extension registry configuration failed.");
        }

        extended = builder.Finish();
        return this;
    }

    /// <summary>Uses a frozen extension registry after the 0x68 prefix.</summary>
    /// <param name="registry">The extension registry to use.</param>
    /// <returns>This builder, for chaining.</returns>
    public OpcodeRegistryBuilder UseExtendedRegistry(ExtendedOpcodeRegistry registry)
    {
        EnsureUsable();
        extended = registry ?? throw new ArgumentNullException(nameof(registry));
        return this;
    }

    /// <summary>Validates the configuration and produces the frozen registry.</summary>
    /// <returns>The frozen registry with a signature derived from its resolved entries.</returns>
    public OpcodeRegistry Finish()
    {
        EnsureUsable();
        if (extended is not null && handlers[0x68] != UndefinedHandler.Instance)
        {
            invalid = true;
            throw new InvalidOperationException("0x68 must remain undefined when an extension registry is configured.");
        }

        finished = true;
        var frozen = (OpcodeHandler[])handlers.Clone();
        var signature = RegistrySignature.Compute(frozen, extended?.Signature);
        return new OpcodeRegistry(frozen, signature, extended);
    }

    private static OpcodeHandler Resolve(Func<byte, OpcodeHandler> factory, byte argument) =>
        factory(argument) ?? throw new ArgumentException("Handler factory returned null.", nameof(factory));

    private void EnsureUsable()
    {
        if (finished || invalid)
        {
            throw new InvalidOperationException("The opcode registry builder can no longer be modified.");
        }
    }
}
