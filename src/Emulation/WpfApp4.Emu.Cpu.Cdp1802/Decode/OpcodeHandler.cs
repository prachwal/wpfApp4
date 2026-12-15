namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Executes one instruction step for a fetched opcode.</summary>
/// <param name="host">The processor services.</param>
/// <param name="state">The processor state to update.</param>
/// <param name="context">The current cycle context.</param>
public delegate void OpcodeHandler(CpuHost host, ref CpuState state, in CycleContext context);
