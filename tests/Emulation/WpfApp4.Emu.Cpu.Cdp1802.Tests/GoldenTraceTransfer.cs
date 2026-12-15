using WpfApp4.Emu.Cpu.Cdp1802.Trace;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>One expected bus transfer.</summary>
internal sealed record GoldenTraceTransfer(TraceTransferKind Kind, ushort Address, byte Value);
