namespace Embersail.Tests;

/// <summary>Program image and starting state of a fixture.</summary>
internal sealed record GoldenTraceProgram(
    ushort Origin,
    byte[] Bytes,
    IReadOnlyDictionary<int, ushort>? Registers,
    IReadOnlyList<GoldenTraceMemory>? Memory,
    GoldenTraceIo? Io);
