using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Console68000;

public sealed record Console68000MachineSnapshot(CpuSnapshot Cpu, byte[] Ram, Console68000BusSnapshot Bus);
