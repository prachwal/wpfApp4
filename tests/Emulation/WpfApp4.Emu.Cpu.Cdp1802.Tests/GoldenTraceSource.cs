namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Declared provenance of a golden-trace fixture.</summary>
internal sealed record GoldenTraceSource(
    string Kind,
    string Note,
    string Trust,
    string Reference,
    string? Revision,
    string? License,
    string? ProfileNote);
