using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.Plus4;

public enum Plus4Model { Plus4, C16, C116 }

/// <summary>Commodore 16 / Plus/4: 6502 (7501) + TED 7360 + ROM-y BASIC 3.5/KERNAL; stacja dysków 1541 na poziomie KERNAL-a (LOAD z D64/PRG).</summary>
public static class Plus4Machine
{
    public const string ProfileName = "plus4";
    public const int PalClockHz = Ted7360.PalClockHz;
    public const int NtscClockHz = Ted7360.NtscClockHz;
    private const ushort LoadEntry = 0xF04A; // KERNAL: LOAD po JMP ($032E)

    public static BuiltMachine Create(Plus4RomSet roms, bool pal = true, int ramKb = 64,
        DiskEmulationMode diskMode = DiskEmulationMode.Hle, ReadOnlyMemory<byte> driveRom = default)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        if (!Enum.IsDefined(diskMode)) throw new ArgumentOutOfRangeException(nameof(diskMode));
        if (diskMode == DiskEmulationMode.Exact1541 && driveRom.Length != Commodore.Cbm1541DriveMachine.RomSize)
            throw new ArgumentException($"Exact 1541 mode requires a {Commodore.Cbm1541DriveMachine.RomSize}-byte drive ROM.", nameof(driveRom));
        var keyboard = new Plus4Keyboard(roms.Kernal);
        var bus = new Plus4Bus(roms, keyboard, pal, ramKb);
        var clockHz = pal ? PalClockHz : NtscClockHz;
        var userPort = new Plus4UserPort6529();
        var rs232Endpoint = new SerialHostEndpoint();
        var acia = new Mos6551(rs232Endpoint, clockHz);
        bus.UserPort = userPort;
        bus.Acia = acia;
        var cpu = new Cpu6502(bus);
        var disk = new Commodore.C64DiskDrive(LoadEntry, directoryStart: 0x1001, layout: Commodore.C64DiskDrive.LoadLayout.Plus4, saveEntry: 0xF194, allowG64: diskMode == DiskEmulationMode.Exact1541);
        var iecBus = new CbmIecBus();
        if (diskMode == DiskEmulationMode.Hle) iecBus.Attach(disk);
        bus.IecBus = iecBus;
        Commodore.Cbm1541DriveMachine? exactDrive = null;
        if (diskMode == DiskEmulationMode.Exact1541)
        {
            var drive = exactDrive = new Commodore.Cbm1541DriveMachine(driveRom.Span, clockHz);
            disk.ImageChanged += image => { if (image is null) drive.EjectDisk(); else drive.LoadD64(image, writeProtected: !disk.IsWritable); };
            disk.G64ImageChanged += image => { if (image is null) drive.EjectDisk(); else drive.LoadG64(image, writeProtected: !disk.IsWritable); };
            disk.D64FlushRequested += drive.FlushD64;
            _ = new Commodore.Cbm1541IecBinding(drive, iecBus);
        }
        bus.IecBinding = new Plus4IecBinding(bus, iecBus);
        var core = new Plus4CpuCore(cpu, bus, disk, exactDrive, diskMode);
        WpfApp4.Emu.Abstractions.IDevice[] machineDevices = exactDrive is null ? [disk, userPort, acia] : [disk, exactDrive, userPort, acia];
        var machine = new Machine(core, bus, machineDevices, new MachineTiming(clockHz));
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = keyboard,
            ["userport"] = userPort,
            ["rs232"] = rs232Endpoint,
            ["serial-line"] = acia,
            ["iec"] = iecBus,
            ["cassette"] = bus.Tape,
            ["floppy"] = new WpfApp4.Emu.Devices.Fdc.FloppyDriveSet([disk]),
        };
        if (exactDrive is not null) devices["drive1541"] = exactDrive;
        return new BuiltMachine(machine, devices);
    }

    private sealed class Plus4CpuCore(Cpu6502 cpu, Plus4Bus bus, Commodore.C64DiskDrive disk,
        Commodore.Cbm1541DriveMachine? exactDrive, DiskEmulationMode diskMode) : IDebuggableCpu, IInterruptible, IMachineSnapshot
    {
        public string Name => "MOS 7501 (Plus/4)";
        public string MachineKey => ProfileName;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset()
        {
            bus.Reset();
            cpu.Reset();
            disk.Reset();
            exactDrive?.Reset();
        }

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest()) Reset(); // wlozenie/wysuniecie kartridza
            if (cpu.Halted) return new CpuStepResult(0, true);
            var stolen = 0;
            while (cpu.InstructionBoundary && bus.CpuStalled && stolen < 200) { bus.Advance(1); stolen++; } // TED zabiera cykle na pobranie znakow
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.Entry && disk.TryLoad(this, bus)) return new CpuStepResult(6, false); // LOAD z D64/PRG zamiast IEC
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.SaveEntryAddress && disk.TrySave(this, bus)) return new CpuStepResult(6, false); // SAVE do D64 zamiast IEC
            var cycles = stolen;
            do
            {
                cpu.SetIrq(bus.Irq);
                cpu.Tick();
                cycles += bus.AdvanceCpuCycle();
            }
            while (!cpu.InstructionBoundary && !cpu.Halted);
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuSnapshot Capture() => cpu.Capture() with { CpuName = Name };

        public void Restore(CpuSnapshot snapshot)
        {
            if (snapshot.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do rdzenia Plus/4.", nameof(snapshot));
            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();

        public IReadOnlyDictionary<string, byte[]> CaptureSections() => new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cpu"] = JsonSerializer.SerializeToUtf8Bytes(Capture()),
            ["bus"] = JsonSerializer.SerializeToUtf8Bytes(bus.CaptureState())
        };

        public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
        {
            var cpuState = Read<CpuSnapshot>(sections, "cpu");
            var busState = Read<Plus4BusState>(sections, "bus");
            if (cpuState.CpuName != Name) throw new ArgumentException("Snapshot nie pasuje do CPU Plus/4.", nameof(sections));
            bus.RestoreState(busState);
            Restore(cpuState);
        }

        private static T Read<T>(IReadOnlyDictionary<string, byte[]> sections, string key) =>
            sections.TryGetValue(key, out var data) ? JsonSerializer.Deserialize<T>(data) ?? throw new ArgumentException($"Pusta sekcja snapshotu: {key}.", nameof(sections))
            : throw new ArgumentException($"Brak sekcji snapshotu: {key}.", nameof(sections));
    }
}
