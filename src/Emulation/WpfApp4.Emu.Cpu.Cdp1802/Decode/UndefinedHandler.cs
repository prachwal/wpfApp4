namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Placeholder handler installed for every opcode without an implementation.</summary>
/// <remarks>
/// The instance is an identity marker: <see cref="OpcodeRegistry.IsDefined"/> compares against it,
/// and fetch records the trap before any handler is dispatched. Dispatching it is a programming error.
/// </remarks>
public static class UndefinedHandler
{
    /// <summary>Gets the shared sentinel handler used to mark undefined entries.</summary>
    public static OpcodeHandler Instance { get; } = ThrowingHandler;

    private static void ThrowingHandler(CpuHost host, ref CpuState state, in CycleContext context) =>
        throw new InvalidOperationException($"Undefined opcode 0x{context.Opcode:X2} was dispatched.");
}
