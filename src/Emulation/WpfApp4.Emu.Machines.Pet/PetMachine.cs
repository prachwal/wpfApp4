using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Commodore PET (2001/4032/8032/8096): 6502, PIA1/PIA2, VIA 6522, pamięć ekranu pod 8000h i ROM-y BASIC/EDIT/KERNAL.</summary>
public static class PetMachine
{
    public const string ProfileName = PetModelKeys.Pet2001ThirtyTwo;

    public static BuiltMachine Create(PetModel model, PetRomSet roms)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(roms);
        var keyboard = new PetKeyboard(roms.Editor.Span, model.BusinessKeyboard);
        var ieee = new Ieee.PetIeeeBus();
        var disk = new PetIeeeDiskDrive(8);
        ieee.AttachDevice(disk);
        var bus = new PetBus(model, roms, keyboard, ieee);
        var (cassette1, cassette2) = CreateRecorders(bus, model, "PET");
        var cpu = new Cpu6502(bus);
        var core = new PetCpuCore(cpu, bus);
        var machine = new Machine(core, bus, [keyboard, cassette1, cassette2, bus.Speaker, bus.UserPort], new MachineTiming(model.ClockHz), continueWhenHalted: true);
        IReadOnlyDictionary<string, IDevice> devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["ieee"] = ieee,
            ["keyboard"] = keyboard,
            ["cassette"] = cassette1,
            ["cassette2"] = cassette2,
            ["speaker"] = bus.Speaker,
            ["userport"] = bus.UserPort,
            ["pia1"] = bus.Pia1,
            ["pia2"] = bus.Pia2,
            ["via"] = bus.Via,
            ["floppy"] = new WpfApp4.Emu.Devices.Fdc.FloppyDriveSet([disk])
        };
        return new BuiltMachine(machine, devices);
    }

    /// <summary>Oba magnetofony: silnik i zapis z płytki, odczyt na CA1 PIA1 i CB1 VIA, styki klawiszy na PA4/PA5.</summary>
    internal static (CassetteDeck First, CassetteDeck Second) CreateRecorders(PetBus bus, PetModel model, string label)
    {
        var first = new CassetteDeck(() => bus.Cassette1MotorOn, bus.SetCassette1Read, () => bus.CassetteWriteLevel,
            model.ClockHz, label + " cassette 1", supportsTapPlaybackSpeed: true, sampleOut: () => bus.CassetteWriteLevel ? (byte)0xC0 : (byte)0x40,
            tapPulseIn: bus.PulseCassette1Read, tapPulsesFromFullWriteCycle: true);
        var second = new CassetteDeck(() => bus.Cassette2MotorOn, bus.SetCassette2Read, () => bus.CassetteWriteLevel,
            model.ClockHz, label + " cassette 2", supportsTapPlaybackSpeed: true, sampleOut: () => bus.CassetteWriteLevel ? (byte)0xC0 : (byte)0x40,
            tapPulseIn: bus.PulseCassette2Read, tapPulsesFromFullWriteCycle: true);
        bus.Cassette1KeyDown = () => first.Mode != CassetteMode.Stopped;
        bus.Cassette2KeyDown = () => second.Mode != CassetteMode.Stopped;
        return (first, second);
    }

    private sealed class PetCpuCore(Cpu6502 cpu, PetBus bus) : IDebuggableCpu, IInterruptible, IMachineSnapshot
    {
        public string Name => "MOS 6502 (PET)";

        public string MachineKey => bus.Model.Key;

        public long TotalCycles => cpu.TotalCycles;

        public bool Halted => cpu.Halted;

        public uint ProgramCounter => cpu.ProgramCounter;

        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset()
        {
            bus.Reset();
            cpu.Reset();
        }

        public CpuStepResult Step()
        {
            if (cpu.Halted) return new CpuStepResult(0, true);
            var cycles = 0;
            do
            {
                cpu.SetIrq(bus.Irq);
                cpu.Tick();
                bus.Advance(1);
                cycles++;
            }
            while (!cpu.InstructionBoundary && !cpu.Halted);
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuSnapshot Capture() => cpu.Capture() with { CpuName = Name };

        public void Restore(CpuSnapshot snapshot)
        {
            if (snapshot.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do rdzenia PET-a.", nameof(snapshot));
            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);

        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);

        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);

        public void RaiseNmi() => cpu.RaiseNmi();

        public IReadOnlyDictionary<string, byte[]> CaptureSections() => new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cpu"] = JsonSerializer.SerializeToUtf8Bytes(Capture()),
            ["ram"] = bus.ReadRamSnapshot(),
            ["bus"] = JsonSerializer.SerializeToUtf8Bytes(bus.CaptureState())
        };

        public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
        {
            if (!sections.TryGetValue("cpu", out var cpuState) || !sections.TryGetValue("ram", out var ram)
                || !sections.TryGetValue("bus", out var busState))
                throw new ArgumentException("W migawce PET-a brakuje sekcji.", nameof(sections));
            var snapshot = JsonSerializer.Deserialize<CpuSnapshot>(cpuState) ?? throw new ArgumentException("Pusta sekcja CPU.", nameof(sections));
            var state = JsonSerializer.Deserialize<PetBusState>(busState) ?? throw new ArgumentException("Pusta sekcja układów.", nameof(sections));
            bus.WriteRamSnapshot(ram);
            bus.RestoreState(state);
            Restore(snapshot);
        }
    }
}

/// <summary>Klucze profili PET-a (spójne z <see cref="PetModel.Key"/>).</summary>
public static class PetModelKeys
{
    public const string Pet2001Eight = "pet-2001-8k";
    public const string Pet2001Sixteen = "pet-2001-16k";
    public const string Pet2001ThirtyTwo = "pet-2001-32k";
    public const string Pet4016 = "pet-4000-16k";
    public const string Pet4032 = "pet-4000-32k";
    public const string Pet8032 = "pet-8000-32k";
    public const string Pet8096 = "pet-8000-96k";
}
