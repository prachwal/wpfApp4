using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.I8080;

/// <summary>Monitor presentation of the Intel 8080: registers, flag bits and the 64 KB address space.</summary>
public static class Intel8080Monitor
{
    public static CpuMonitorDefinition Instance { get; } = new(
        DisplayName: "Intel 8080",
        Groups:
        [
            new CpuMonitorGroup("Registers",
            [
                new CpuMonitorRegister("PC", 16),
                new CpuMonitorRegister("SP", 16),
                new CpuMonitorRegister("A", 8),
                new CpuMonitorRegister("F", 8),
                new CpuMonitorRegister("B", 8),
                new CpuMonitorRegister("C", 8),
                new CpuMonitorRegister("D", 8),
                new CpuMonitorRegister("E", 8),
                new CpuMonitorRegister("H", 8),
                new CpuMonitorRegister("L", 8),
            ]),
        ],
        Flags:
        [
            new CpuMonitorFlag(7, 'S', "Sign"),
            new CpuMonitorFlag(6, 'Z', "Zero"),
            new CpuMonitorFlag(5, '-', "Unused"),
            new CpuMonitorFlag(4, 'A', "Auxiliary carry"),
            new CpuMonitorFlag(3, '-', "Unused"),
            new CpuMonitorFlag(2, 'P', "Parity"),
            new CpuMonitorFlag(1, '1', "Always set"),
            new CpuMonitorFlag(0, 'C', "Carry"),
        ],
        AddressMask: 0xFFFF)
    {
        FlagsRegister = "F",
    };
}
