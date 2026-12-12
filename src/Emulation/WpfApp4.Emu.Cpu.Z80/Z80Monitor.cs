using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Z80;

/// <summary>Monitor presentation of the Z80: register groups, flag bits and the 64 KB address space.</summary>
public static class Z80Monitor
{
    public static CpuMonitorDefinition Instance { get; } = new(
        DisplayName: "Zilog Z80",
        Groups:
        [
            new CpuMonitorGroup("Main",
            [
                new CpuMonitorRegister("AF", 16),
                new CpuMonitorRegister("BC", 16),
                new CpuMonitorRegister("DE", 16),
                new CpuMonitorRegister("HL", 16),
                new CpuMonitorRegister("SP", 16),
                new CpuMonitorRegister("PC", 16),
            ]),
            new CpuMonitorGroup("Alternate",
            [
                new CpuMonitorRegister("AF'", 16),
                new CpuMonitorRegister("BC'", 16),
                new CpuMonitorRegister("DE'", 16),
                new CpuMonitorRegister("HL'", 16),
            ]),
            new CpuMonitorGroup("Index",
            [
                new CpuMonitorRegister("IX", 16),
                new CpuMonitorRegister("IY", 16),
                new CpuMonitorRegister("I", 8),
                new CpuMonitorRegister("R", 8),
            ]),
        ],
        Flags:
        [
            new CpuMonitorFlag(7, 'S', "Sign"),
            new CpuMonitorFlag(6, 'Z', "Zero"),
            new CpuMonitorFlag(5, '5', "Bit 5"),
            new CpuMonitorFlag(4, 'H', "Half-carry"),
            new CpuMonitorFlag(3, '3', "Bit 3"),
            new CpuMonitorFlag(2, 'P', "Parity/Overflow"),
            new CpuMonitorFlag(1, 'N', "Add/Subtract"),
            new CpuMonitorFlag(0, 'C', "Carry"),
        ],
        AddressMask: 0xFFFF)
    {
        FlagsRegister = "F",
        FlagsPairRegister = "AF",
    };
}
