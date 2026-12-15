using Embersail.Cdp1802;

namespace Embersail.Tests;

/// <summary>One expected machine cycle.</summary>
internal sealed record GoldenTraceCycle(
    StepStatus Status,
    MachineCycle Cycle,
    byte Opcode,
    byte? Stage,
    long ClocksBefore,
    long ClocksAfter,
    IReadOnlyList<GoldenTraceTransfer> Transfers);
