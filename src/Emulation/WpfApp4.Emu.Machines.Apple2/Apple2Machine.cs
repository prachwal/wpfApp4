using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed class Apple2Machine
{
    public const int ClockHz = 1_022_727;
    public const int RomLength = Apple2Bus.RomLength;
    private Apple2Machine(Machine machine, Apple2Bus bus, Apple2CassetteInterface cassette)
    { Machine = machine; Bus = bus; Cassette = cassette; }
    public Machine Machine { get; }
    public Apple2Bus Bus { get; }
    public Apple2CassetteInterface Cassette { get; }
    public void Reset() { Bus.Reset(); Machine.Reset(); }

    public static Apple2Machine Create(byte[] rom, Apple2ExpansionBus? expansions = null, Action<long>? speakerClick = null,
        Apple2CassetteInterface? cassette = null, byte[]? programmerAidRom = null, byte[]? extendedRom = null)
    {
        cassette ??= new Apple2CassetteInterface();
        Apple2Bus bus = new(rom, expansions, speakerClick, cassette, programmerAidRom, extendedRom);
        List<WpfApp4.Emu.Abstractions.IDevice> devices = [bus.Expansions, cassette];
        Cpu6502 cpu = new(bus);
        bus.Expansions.SetIrqSink(cpu.SetIrq);
        bus.SetCycleSource(() => cpu.TotalCycles);
        Machine machine = new(cpu, bus, devices, new MachineTiming(ClockHz));
        Apple2Machine apple2 = new(machine, bus, cassette);
        apple2.Reset();
        return apple2;
    }
}
