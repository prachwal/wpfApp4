namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Compatibility entry point for the phase-1 minimal preset.</summary>
/// <remarks>
/// The opcode table is shared with <see cref="Cdp1802Registry"/>; the name is kept so
/// phase-1 callers keep a stable API. The minimal builder does not require I/O or DMA adapters.
/// </remarks>
public static class Minimal1802Registry
{
    /// <summary>Creates the frozen registry.</summary>
    /// <returns>The complete registry table.</returns>
    public static OpcodeRegistry Create() => Cdp1802Registry.Create();
}
