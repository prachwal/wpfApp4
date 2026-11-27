using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Builds an emulated ZX Spectrum (48K, 128K, +2, or +3) wired with Z80, ULA, memory, keyboard, tape deck, and optional AY.</summary>
public static class ZxMachine
{
    public static BuiltMachine Create(ZxSpectrumModel model, byte[] romBytes)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(romBytes);

        var memory = new ZxMemory(model, romBytes);
        var ula = new ZxUla(model.FrameTStates);
        var keyboard = new ZxKeyboard(ula);
        var tape = new ZxTapeDeck();
        var bus = new ZxBus(model, memory, ula, keyboard, tape);
        var cpu = new CpuZ80(bus, bus);
        bus.AttachCpu(cpu);

        var machine = new Machine(cpu, bus, [bus], new MachineTiming(model.ClockHz), continueWhenHalted: true);
        machine.Reset();

        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = keyboard,
            ["tape"] = tape,
        };

        if (bus.Ay is not null)
        {
            devices["ay"] = bus.Ay;
        }

        return new BuiltMachine(machine, devices);
    }
}
