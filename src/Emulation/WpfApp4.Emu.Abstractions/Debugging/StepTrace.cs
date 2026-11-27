namespace WpfApp4.Emu.Abstractions.Debugging;

public readonly record struct StepTrace(uint Pc, long CycleBefore, int Cycles, uint[] RegistersBefore, uint[] RegistersAfter);
