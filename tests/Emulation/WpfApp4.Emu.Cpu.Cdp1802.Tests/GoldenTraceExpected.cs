using WpfApp4.Emu.Cpu.Cdp1802;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Expected final processor state.</summary>
internal sealed record GoldenTraceExpected(
    byte D,
    bool? DF,
    bool? Q,
    byte? X,
    byte? P,
    bool? IE,
    ushort R0,
    IReadOnlyDictionary<int, ushort>? Registers,
    IReadOnlyList<GoldenTraceMemory>? Memory,
    long TotalClocks,
    bool Idle,
    StepStatus RunStatus,
    IReadOnlyDictionary<byte, byte>? Io);
