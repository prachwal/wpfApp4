using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Apple2e;

/// <summary>Enhanced Apple IIe (WDC 65C02, 128 KiB RAM, slots 1-7).</summary>
public sealed class Apple2eMachine
{
    public const int ClockHz = 1_022_727;
    public const int RomLength = Apple2eBus.RomLength;

    private Apple2eMachine(Machine machine, Apple2eBus bus, Apple2CassetteInterface cassette)
    {
        Machine = machine;
        Bus = bus;
        Cassette = cassette;
    }

    public Machine Machine { get; }
    public Apple2eBus Bus { get; }
    public Apple2CassetteInterface Cassette { get; }

    public void Reset()
    {
        Bus.Reset();
        Machine.Reset();
    }

    public static Apple2eMachine Create(
        byte[] rom,
        Apple2ExpansionBus? expansions = null,
        Action<long>? speakerClick = null,
        Apple2CassetteInterface? cassette = null,
        Cpu6502Variant cpuVariant = Cpu6502Variant.Cmos65C02)
    {
        cassette ??= new Apple2CassetteInterface();
        Apple2eBus bus = new(rom, expansions, speakerClick, cassette);
        List<IDevice> devices = [bus.Expansions, cassette];
        Cpu6502 cpu = new(bus, cpuVariant);
        bus.Expansions.SetIrqSink(cpu.SetIrq);
        bus.SetCycleSource(() => cpu.TotalCycles);
        Machine machine = new(cpu, bus, devices, new MachineTiming(ClockHz));
        Apple2eMachine apple2e = new(machine, bus, cassette);
        apple2e.Reset();
        return apple2e;
    }
}
