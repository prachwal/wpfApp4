using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Msx;

/// <summary>Składa MSX1 (NTSC): Z80 3,58 MHz (IM 1, IRQ = przerwanie VDP), TMS9918A, AY-3-8910, PPI, sloty i kartridż w slocie 1.</summary>
public static class MsxMachine
{
    private static readonly string[] DriveLabels = ["A", "B"];

    /// <param name="bios">BIOS 32 KB (C-BIOS albo CF-3300) lub 48 KB (C-BIOS z logo); układ klawiatury wg bajtu 0x2C.</param>
    /// <param name="diskRom">ROM dysku CF-3300 (16 KB) → slot 3 rozszerzony, ROM w 3-1, WD2793 (<see cref="MsxDiskInterface"/>) z napędami A: i B:.</param>
    /// <param name="diskImagePath">Obraz 720/360 KB włożony do A: przy starcie (tylko z <paramref name="diskRom"/>).</param>
    public static BuiltMachine Create(byte[] bios, byte[]? diskRom = null, string? diskImagePath = null, bool diskWritable = false,
        IMsxCartridge? cartridge = null, MsxPrinter? printer = null, byte[]? msx2SubRom = null)
    {
        ArgumentNullException.ThrowIfNull(bios);
        var memory = new MsxMemory(bios, diskRom, msx2SubRom is not null, msx2SubRom) { Cartridge = cartridge };
        var keyboard = new MsxKeyboard(MsxKeyboard.ForBios(bios));
        var disk = diskRom is null ? null : new MsxDiskInterface();
        printer ??= new MsxPrinter();
        var bus = new MsxBus(memory, keyboard, disk, printer);
        var cpu = new CpuZ80(bus, bus) { M1Wait = true };
        if (bus.Vdp2 is not null) cpu.PortAccessStarting = bus.SynchronizePortAccess;
        var core = new MsxCpuCore(cpu, bus);
        bus.AttachCpu(core);
        var machine = new Machine(core, bus, [bus], new MachineTiming(MsxModel.ClockHz), continueWhenHalted: true);
        machine.Reset();
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = keyboard,
            ["ay"] = bus.Ay,
            ["printer"] = printer,
        };
        if (disk is not null)
        {
            var drives = DriveLabels.Select((label, i) => new FloppyDrive(disk.Controller, i, label, MsxDiskInterface.Formats)).ToArray();
            if (diskImagePath is not null) drives[0].Insert(diskImagePath, diskWritable);
            devices["floppy"] = new FloppyDriveSet(drives);
        }
        return new BuiltMachine(machine, devices);
    }

    /// <summary>Z80 ze stanem WAIT M1; przed krokiem odbiera impuls /RESET z portu kartridża.</summary>
    private sealed class MsxCpuCore(CpuZ80 cpu, MsxBus bus) : IDebuggableCpu, IInterruptible
    {
        private long _totalCycles;

        public string Name => cpu.Name;
        public long TotalCycles => _totalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset()
        {
            cpu.Reset();
            _totalCycles = 0;
        }

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest())
            {
                bus.Reset();
                Reset();
            }
            var step = cpu.Step();
            _totalCycles += step.Cycles;
            return step;
        }

        public CpuSnapshot Capture() => cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => cpu.Restore(snapshot);
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
