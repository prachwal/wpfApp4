namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>I/O port inputs declared by a fixture.</summary>
internal sealed record GoldenTraceIo(IReadOnlyDictionary<byte, byte> Inputs);
