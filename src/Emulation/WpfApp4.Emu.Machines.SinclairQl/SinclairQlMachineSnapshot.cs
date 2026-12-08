using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.SinclairQl;

public sealed record SinclairQlMachineSnapshot(CpuSnapshot Cpu, byte[] Memory, Zx8302Snapshot Peripheral);
