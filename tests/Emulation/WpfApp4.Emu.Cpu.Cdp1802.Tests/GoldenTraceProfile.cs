namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Initialization profile of a golden-trace fixture.</summary>
internal sealed record GoldenTraceProfile(string Name, int InitClocks)
{
    /// <summary>Gets the snapshot signature, including the INIT duration.</summary>
    public string Signature => $"{Name}/{InitClocks}T";
}
