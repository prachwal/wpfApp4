using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>Monitor presentation of the MOS 6502: registers, flag bits and the 64 KB address space.</summary>
public static class Mos6502Monitor
{
    public static CpuMonitorDefinition Instance { get; } = new(
        DisplayName: "MOS 6502",
        Groups:
        [
            new CpuMonitorGroup("Registers",
            [
                new CpuMonitorRegister("PC", 16),
                new CpuMonitorRegister("A", 8),
                new CpuMonitorRegister("X", 8),
                new CpuMonitorRegister("Y", 8),
                new CpuMonitorRegister("SP", 8),
            ]),
        ],
        Flags:
        [
            new CpuMonitorFlag(7, 'N', "Negative"),
            new CpuMonitorFlag(6, 'V', "Overflow"),
            new CpuMonitorFlag(5, '-', "Unused"),
            new CpuMonitorFlag(4, 'B', "Break"),
            new CpuMonitorFlag(3, 'D', "Decimal"),
            new CpuMonitorFlag(2, 'I', "Interrupt disable"),
            new CpuMonitorFlag(1, 'Z', "Zero"),
            new CpuMonitorFlag(0, 'C', "Carry"),
        ],
        AddressMask: 0xFFFF)
    {
        FlagsRegister = "P",
    };
}
