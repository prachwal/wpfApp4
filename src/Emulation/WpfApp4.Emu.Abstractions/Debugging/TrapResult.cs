namespace WpfApp4.Emu.Abstractions.Debugging;

public readonly record struct TrapResult(int Cycles, bool StopMachine = false);

public delegate TrapResult TrapHandler(IDebuggableCpu cpu, IBus bus);
