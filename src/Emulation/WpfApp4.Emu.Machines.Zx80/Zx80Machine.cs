using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// Builds an emulated unexpanded ZX80: Z80 CPU + 4 KB ROM at 0x0000 + 1 KB RAM at 0x4000 (mirrored
/// through the upper address space), 8×5 keyboard matrix, partial-decode ports and the M1-fetch
/// ULA video. The generic <see cref="Machine"/> runner drives it instruction by instruction with
/// <c>continueWhenHalted: true</c> — the ZX80's video rhythm comes out of the HALT loop itself,
/// pumped by <see cref="Zx80CpuPump"/>, not by the runner's halt stop.
/// </summary>
public static class Zx80Machine
{
    public const int ClockHz = 3_250_000;
    public const int FrameRate = 50;
    /// <summary>Approximate PAL frame length at ~3.25 MHz / 50 Hz — a cycle budget, not a hard
    /// frame boundary; row/scanline positioning is driven entirely by the ROM's own B register.</summary>
    public const int FrameCycles = 65_000;

    public static BuiltMachine Create(byte[] romBytes)
    {
        ArgumentNullException.ThrowIfNull(romBytes);

        Zx80Bus bus = new(romBytes);
        CpuZ80 cpu = new(bus, bus.Ports);
        bus.AttachCpu(cpu);
        // The video substitution rides the M1 fetch: the bus sees every first opcode byte.
        cpu.OpcodeFetchObserver = bus;

        var machine = new Machine(new Zx80CpuPump(cpu, bus.Ula), bus, [bus, bus.Keyboard], new MachineTiming(ClockHz), continueWhenHalted: true);
        machine.Reset();

        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = bus.Keyboard,
        };

        return new BuiltMachine(machine, devices);
    }
}
