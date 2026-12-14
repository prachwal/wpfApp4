using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// Builds an emulated unexpanded ZX81: Z80 CPU + 8 KB ROM at 0x0000 + 1 KB RAM at 0x4000 mirrored
/// across the whole 0x4000-0xFFFF range (the ROM's RAM-CHECK depends on it), 8×5 keyboard matrix,
/// NMI enable/disable ports and the two-tier ULA video. The generic <see cref="Machine"/> runner
/// drives it instruction by instruction with <c>continueWhenHalted: true</c> — the ROM halts while
/// drawing the border and expects the NMI tier to wake it, so the runner's halt stop must be off,
/// exactly as for the ZX80.
/// </summary>
public static class Zx81Machine
{
    public const int ClockHz = 3_250_000;
    public const int FrameRate = 50;
    /// <summary>Approximate PAL frame length at ~3.25 MHz / 50 Hz — a cycle budget, not a hard
    /// frame boundary; row/scanline positioning is driven entirely by the ROM's own B register and
    /// the R-wrap interrupt timing.</summary>
    public const int FrameCycles = 65_000;

    public static BuiltMachine Create(byte[] romBytes)
    {
        ArgumentNullException.ThrowIfNull(romBytes);

        Zx81Bus bus = new(romBytes);
        CpuZ80 cpu = new(bus, bus.Ports);
        bus.AttachCpu(cpu);
        // The video substitution rides the M1 fetch: the bus sees every first opcode byte.
        cpu.OpcodeFetchObserver = bus;

        Zx81CpuPump pump = new(cpu, bus.Ula);
        bus.AttachPump(pump);
        var machine = new Machine(pump, bus, [bus, bus.Keyboard], new MachineTiming(ClockHz), continueWhenHalted: true);
        machine.Reset();

        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = bus.Keyboard,
        };

        return new BuiltMachine(machine, devices);
    }
}
