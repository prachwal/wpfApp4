using Embersail.Cdp1802.Trace;

namespace Embersail.Tests;

/// <summary>One expected bus transfer.</summary>
internal sealed record GoldenTraceTransfer(TraceTransferKind Kind, ushort Address, byte Value);
