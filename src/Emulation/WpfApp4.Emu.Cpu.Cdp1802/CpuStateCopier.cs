namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Copies processor state without sharing mutable arrays.</summary>
internal static class CpuStateCopier
{
    /// <summary>Creates an independent copy of the supplied state.</summary>
    /// <param name="source">The state to copy.</param>
    /// <returns>The copied state.</returns>
    public static CpuState Clone(CpuState source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var copy = new CpuState();
        copy.CopyFrom(source);
        return copy;
    }
}
