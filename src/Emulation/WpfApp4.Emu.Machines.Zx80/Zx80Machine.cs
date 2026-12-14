using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// Builds an emulated ZX80: Z80 CPU + 4 KB ROM at 0x0000 + RAM at 0x4000 (1 KB mirrored through the
/// upper address space, or the 16 KB RAM pack mirrored above 0x8000), 8×5 keyboard matrix,
/// partial-decode ports with the cassette EAR/MIC lines, and the M1-fetch ULA video. The generic
/// <see cref="Machine"/> runner drives it instruction by instruction with
/// <c>continueWhenHalted: true</c> — the ZX80's video rhythm comes out of the HALT loop itself,
/// pumped by <see cref="Zx80CpuPump"/>, not by the runner's halt stop.
///
/// <para>The cassette deck ticks from the runner's device list at the 1 MHz tape clock
/// (<see cref="MachineTiming"/>'s device clock — the same 3.25 MHz → 1 MHz conversion with the
/// remainder the source machine does per instruction around its tape tick).</para>
/// </summary>
public static class Zx80Machine
{
    public const int ClockHz = 3_250_000;
    public const int FrameRate = 50;
    /// <summary>Approximate PAL frame length at ~3.25 MHz / 50 Hz — a cycle budget, not a hard
    /// frame boundary; row/scanline positioning is driven entirely by the ROM's own B register.</summary>
    public const int FrameCycles = 65_000;

    /// <summary>The cassette transport ticks at 1 MHz (pulse durations are 1 MHz ticks).</summary>
    public const int TapeClockHz = 1_000_000;

    public static BuiltMachine Create(byte[] romBytes, int ramBytes = Zx80Bus.RamSize)
    {
        ArgumentNullException.ThrowIfNull(romBytes);

        Zx80Bus bus = new(romBytes, ramBytes);
        CpuZ80 cpu = new(bus, bus.Ports);
        bus.AttachCpu(cpu);
        // The video substitution rides the M1 fetch: the bus sees every first opcode byte.
        cpu.OpcodeFetchObserver = bus;

        var machine = new Machine(new Zx80CpuPump(cpu, bus.Ula), bus, [bus, bus.Keyboard, bus.Tape], new MachineTiming(ClockHz, TapeClockHz), continueWhenHalted: true);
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
