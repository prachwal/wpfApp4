using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Atari800;

public static class Atari800Machine
{
    public const string ProfileName = "atari-800";
    public const string XlProfileName = "atari-800xl";

    public static BuiltMachine Create(byte[] osRom, int ramKb = 48, bool pal = false,
        Atari810FirmwareRevision driveFirmware = Atari810FirmwareRevision.C)
    {
        var bus = new Atari800Bus(osRom, ramKb, pal);
        return Create(bus, ProfileName, "Atari 800", driveFirmware);
    }

    public static BuiltMachine CreateXl(byte[] osRom, byte[] basicRom, bool pal = false,
        Atari810FirmwareRevision driveFirmware = Atari810FirmwareRevision.C, int ramKb = 64)
    {
        var bus = new Atari800Bus(osRom, basicRom, pal, ramKb);
        return Create(bus, XlProfileName, "Atari 800XL", driveFirmware);
    }

    public static BuiltMachine Create(Atari800Profile profile, byte[] osRom, byte[]? basicRom = null,
        Atari810FirmwareRevision driveFirmware = Atari810FirmwareRevision.C)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.IsXl
            ? CreateXl(osRom, basicRom ?? throw new ArgumentNullException(nameof(basicRom)), profile.IsPal, driveFirmware, profile.RamKb)
            : Create(osRom, profile.RamKb, profile.IsPal, driveFirmware);
    }

    private static BuiltMachine Create(Atari800Bus bus, string profileName, string modelName,
        Atari810FirmwareRevision driveFirmware)
    {
        var drive = new AtariSioDiskDrive(bus.ClockHz, driveFirmware) { SerialBus = bus };
        var cassette = new AtariCasTapeDeck(bus);
        var cpu = new Cpu6502(new Atari800CpuBus(bus));
        var core = new Atari800CpuCore(cpu, bus, profileName, modelName);
        var machine = new Machine(core, bus, [bus, drive, cassette], new MachineTiming(bus.ClockHz));
        machine.Traps.Add(0xE459, drive.HandleSio);
        machine.Reset();
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["antic"] = bus.Antic,
            ["gtia"] = bus.Gtia,
            ["pokey"] = bus.Pokey,
            ["pia"] = bus.Pia,
            ["keyboard"] = bus.Keyboard,
            ["d1"] = drive,
            ["cassette"] = cassette,
        };
        return new BuiltMachine(machine, devices);
    }

    private sealed class Atari800CpuCore(Cpu6502 cpu, Atari800Bus bus, string profileName, string modelName) : IDebuggableCpu, IInterruptible, ICpuInstructionSlice
    {
        private bool _nmi;

        public string Name => $"MOS 6502 ({modelName})";
        public string MachineKey => profileName;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted && !bus.ResetPending;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;
        public bool IsInstructionSliceContinuation => !cpu.InstructionBoundary;

        public void Reset()
        {
            _nmi = false;
            cpu.Reset();
        }

        public CpuStepResult Step()
        {
            var cycles = 0;
            do
            {
                TickCpu();
                bus.Advance(1);
                cycles++;
            }
            while (!cpu.InstructionBoundary && !cpu.Halted);
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuStepResult StepSlice() => TickCpu();

        private CpuStepResult TickCpu()
        {
            if ((cpu.InstructionBoundary || cpu.Halted) && bus.TakeCartridgeRestartRequest())
            {
                bus.Reset();
                Reset();
            }
            else if ((cpu.InstructionBoundary || cpu.Halted) && bus.TakeResetRequest())
            {
                bus.PressSystemReset();
                if (bus.IsXl) Reset();
            }
            cpu.SetIrq(bus.IrqAsserted);
            var nmi = bus.NmiAsserted;
            if (nmi && !_nmi) cpu.RaiseNmi();
            _nmi = nmi;
            cpu.Rdy = !bus.Antic.CpuStolenThisCycle;
            cpu.Tick();
            return new CpuStepResult(1, cpu.Halted);
        }

        public CpuSnapshot Capture() => cpu.Capture() with { CpuName = Name };

        public void Restore(CpuSnapshot snapshot)
        {
            if (snapshot.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do rdzenia Atari 800.", nameof(snapshot));
            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}

internal sealed class Atari800CpuBus(Atari800Bus bus) : IBus
{
    public byte Read(uint address) => bus.ReadCpu(address);
    public void Write(uint address, byte value) => bus.Write(address, value);
}
