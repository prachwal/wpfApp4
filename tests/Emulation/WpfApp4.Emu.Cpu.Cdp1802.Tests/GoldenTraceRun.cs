using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Observed result of replaying a golden-trace fixture.</summary>
internal sealed record GoldenTraceRun(
    StepStatus StopStatus,
    CpuState State,
    CycleTrace Trace,
    CompiledMemoryMap Memory,
    IReadOnlyDictionary<byte, byte> Ports);
