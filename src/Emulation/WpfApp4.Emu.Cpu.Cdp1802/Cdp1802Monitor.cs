using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>
/// Monitor presentation of the CDP1802: register groups, single-bit state registers and the 64 KB address space.
/// Register names match <see cref="IDebuggableCpu"/> (R0–R15, D, P, X, T, DF, IE, Q); the CPU has no flag register,
/// so DF, IE and Q are exposed as 1-bit registers and the flag list stays empty.
/// </summary>
public static class Cdp1802Monitor
{
    public static CpuMonitorDefinition Instance { get; } = new(
        DisplayName: "RCA CDP1802",
        Groups:
        [
            new CpuMonitorGroup("R0-R7",
            [
                new CpuMonitorRegister("R0", 16),
                new CpuMonitorRegister("R1", 16),
                new CpuMonitorRegister("R2", 16),
                new CpuMonitorRegister("R3", 16),
                new CpuMonitorRegister("R4", 16),
                new CpuMonitorRegister("R5", 16),
                new CpuMonitorRegister("R6", 16),
                new CpuMonitorRegister("R7", 16),
            ]),
            new CpuMonitorGroup("R8-R15",
            [
                new CpuMonitorRegister("R8", 16),
                new CpuMonitorRegister("R9", 16),
                new CpuMonitorRegister("R10", 16),
                new CpuMonitorRegister("R11", 16),
                new CpuMonitorRegister("R12", 16),
                new CpuMonitorRegister("R13", 16),
                new CpuMonitorRegister("R14", 16),
                new CpuMonitorRegister("R15", 16),
            ]),
            new CpuMonitorGroup("State",
            [
                new CpuMonitorRegister("D", 8),
                new CpuMonitorRegister("P", 4),
                new CpuMonitorRegister("X", 4),
                new CpuMonitorRegister("T", 8),
                new CpuMonitorRegister("DF", 1),
                new CpuMonitorRegister("IE", 1),
                new CpuMonitorRegister("Q", 1),
            ]),
        ],
        Flags: [],
        AddressMask: 0xFFFF);
}
