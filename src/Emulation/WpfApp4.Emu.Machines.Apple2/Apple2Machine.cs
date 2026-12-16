using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed class Apple2Machine
{
    public const int ClockHz = 1_022_727;
    public const int RomLength = Apple2Bus.RomLength;
    private Apple2Machine(Machine machine, Apple2Bus bus) { Machine = machine; Bus = bus; }
    public Machine Machine { get; }
    public Apple2Bus Bus { get; }
    public void Reset() { Bus.Reset(); Machine.Reset(); }

    public static Apple2Machine Create(byte[] rom, Apple2ExpansionBus? expansions = null, Action? speakerClick = null)
    {
        Apple2Bus bus = new(rom, expansions, speakerClick);
        List<WpfApp4.Emu.Abstractions.IDevice> devices = [bus.Expansions];
        Cpu6502 cpu = new(bus);
        bus.SetCycleSource(() => cpu.TotalCycles);
        Machine machine = new(cpu, bus, devices, new MachineTiming(ClockHz));
        Apple2Machine apple2 = new(machine, bus);
        apple2.Reset();
        return apple2;
    }
}
