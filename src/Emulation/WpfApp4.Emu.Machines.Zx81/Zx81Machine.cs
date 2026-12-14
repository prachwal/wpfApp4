using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// Builds an emulated ZX81: Z80 CPU + 8 KB ROM at 0x0000 + RAM at 0x4000 (1 KB mirrored across the
/// whole range, the 16 KB pack mirrored above 0x8000, or the Memopak-class 56 KB span — the ROM's
/// RAM-CHECK depends on the mirroring rules), 8×5 keyboard matrix, NMI enable/disable ports with
/// the cassette EAR/MIC lines and the two-tier ULA video. The generic <see cref="Machine"/> runner
/// drives it instruction by instruction with <c>continueWhenHalted: true</c> — the ROM halts while
/// drawing the border and expects the NMI tier to wake it, so the runner's halt stop must be off,
/// exactly as for the ZX80.
///
/// <para>The cassette deck ticks from the runner's device list at the 1 MHz tape clock
/// (<see cref="MachineTiming"/>'s device clock); the pump turns its motor on while the ROM executes
/// its SAVE/LOAD code (PC 0x0340-0x03C2), the source machine's per-step motor rule.</para>
/// </summary>
public static class Zx81Machine
{
    public const int ClockHz = 3_250_000;
    public const int FrameRate = 50;
    /// <summary>Approximate PAL frame length at ~3.25 MHz / 50 Hz — a cycle budget, not a hard
    /// frame boundary; row/scanline positioning is driven entirely by the ROM's own B register and
    /// the R-wrap interrupt timing.</summary>
    public const int FrameCycles = 65_000;

    /// <summary>The cassette transport ticks at 1 MHz (pulse durations are 1 MHz ticks).</summary>
    public const int TapeClockHz = 1_000_000;

    /// <summary>The ROM's SAVE/LOAD routine span: the cassette motor runs while the PC is inside it.</summary>
    public const ushort CassetteRoutineStart = 0x0340;
    public const ushort CassetteRoutineEnd = 0x03C3; // exclusive: the last routine byte is 0x03C2

    public static BuiltMachine Create(byte[] romBytes, int ramBytes = Zx81Bus.RamSize)
    {
        ArgumentNullException.ThrowIfNull(romBytes);

        Zx81Bus bus = new(romBytes, ramBytes);
        CpuZ80 cpu = new(bus, bus.Ports);
        bus.AttachCpu(cpu);
        // The video substitution rides the M1 fetch: the bus sees every first opcode byte.
        cpu.OpcodeFetchObserver = bus;

        Zx81CpuPump pump = new(cpu, bus.Ula, bus.Tape);
        bus.AttachPump(pump);
        var machine = new Machine(pump, bus, [bus, bus.Keyboard, bus.Tape], new MachineTiming(ClockHz, TapeClockHz), continueWhenHalted: true);
        machine.Reset();

        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = bus.Keyboard,
            ["tape"] = bus.Tape,
        };

        return new BuiltMachine(machine, devices);
    }
}
