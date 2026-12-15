using Embersail.Cdp1802;
using Embersail.Cdp1802.Trace;
using Embersail.Core.Memory;

namespace Embersail.Tests;

/// <summary>Observed result of replaying a golden-trace fixture.</summary>
internal sealed record GoldenTraceRun(
    StepStatus StopStatus,
    CpuState State,
    CycleTrace Trace,
    SimpleMemoryBus Memory,
    IReadOnlyDictionary<byte, byte> Ports);
