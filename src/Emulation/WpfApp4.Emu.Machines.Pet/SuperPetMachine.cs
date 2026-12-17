using System.Text.Json;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.M6809;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

namespace WpfApp4.Emu.Machines.Pet;

public sealed record SuperPetRomSet(PetRomSet Pet, ReadOnlyMemory<byte> Waterloo6809, ReadOnlyMemory<byte> CharacterGenerator = default)
{
    public const int WaterlooRomSize = 0x6000;
    public const int CharacterGeneratorSize = 0x1000;

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Pet);
        var error = Pet.Validate(PetModel.Pet8032);
        if (error is not null) throw new ArgumentException(error, nameof(Pet));
        if (Waterloo6809.Length != WaterlooRomSize)
            throw new ArgumentException("Zestaw Waterloo musi zawierać ROM-y A–F (24 KiB).", nameof(Waterloo6809));
        if (!CharacterGenerator.IsEmpty && CharacterGenerator.Length != CharacterGeneratorSize)
            throw new ArgumentException("Generator znaków SuperPET musi mieć 4 KiB.", nameof(CharacterGenerator));
    }
}

public static class SuperPetMachine
{
    public const string ProfileName = "superpet-sp9000";

    /// <param name="roms">ROM-y 8032, 24 KB Waterloo i opcjonalnie generator 901640-01 (4 KB).</param>
    /// <param name="start6809">Położenie przełącznika na obudowie przy włączeniu: 6809 uruchamia menu Waterloo,
    /// 6502 BASIC jak w 8032. Później procesor przełącza też program przez rejestr EFF8h.</param>
    public static BuiltMachine Create(SuperPetRomSet roms, bool start6809 = false)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        var keyboard = new PetKeyboard(roms.Pet.Editor.Span, businessKeyboard: true);
        var ieee = new Ieee.PetIeeeBus();
        var disk = new PetIeeeDiskDrive(8);
        ieee.AttachDevice(disk);
        var petBus = new PetBus(PetModel.Pet8032, roms.Pet, keyboard, ieee,
            roms.CharacterGenerator.IsEmpty ? default : roms.CharacterGenerator[PetRomSet.CharactersSize..]);
        var endpoint = new SerialHostEndpoint();
        var acia = new Mos6551(endpoint, PetModel.Pet8032.ClockHz);
        var bus = new SuperPetBus(petBus, roms.Waterloo6809, acia);
        var cpu6502 = new Cpu6502(bus);
        bus.SetCpu6809(true);
        var cpu6809 = new Cpu6809(bus);
        bus.SetCpu6809(false);
        var core = new SuperPetCpuCore(cpu6502, cpu6809, bus, start6809);
        var (cassette1, cassette2) = PetMachine.CreateRecorders(petBus, PetModel.Pet8032, "SuperPET");
        var machine = new Machine(core, bus, [keyboard, cassette1, cassette2, acia, endpoint, petBus.Speaker],
            new MachineTiming(PetModel.Pet8032.ClockHz), continueWhenHalted: true);
        IReadOnlyDictionary<string, IDevice> devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus, ["ieee"] = petBus.Ieee!, ["display"] = petBus, ["keyboard"] = keyboard, ["rs232"] = endpoint,
            ["serial-line"] = acia, ["cassette"] = cassette1, ["cassette2"] = cassette2,
            ["userport"] = petBus.UserPort, ["floppy"] = new WpfApp4.Emu.Devices.Fdc.FloppyDriveSet([disk])
        };
        core.SwitchOn();
        return new BuiltMachine(machine, devices);
    }

    private sealed class SuperPetCpuCore(Cpu6502 cpu6502, Cpu6809 cpu6809, SuperPetBus bus, bool start6809)
        : IDebuggableCpu, IInterruptible, IMachineSnapshot
    {
        private long _cycles;
        private bool Is6809 => bus.Is6809Active;

        public string MachineKey => ProfileName;

        public string Name => Is6809 ? "Motorola 6809 (SuperPET)" : "MOS 6502 (SuperPET)";
        public long TotalCycles => _cycles;
        public bool Halted => Is6809 ? cpu6809.Halted : cpu6502.Halted;
        public uint ProgramCounter => Is6809 ? cpu6809.ProgramCounter : cpu6502.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => Is6809 ? cpu6809.Registers : cpu6502.Registers;

        public void Reset()
        {
            bus.Reset();
            cpu6502.Reset();
            SwitchOn();
            _cycles = 0;
        }

        /// <summary>6809 bierze wektor RESET z ROM-ów Waterloo, widocznych tylko przy aktywnym 6809.</summary>
        public void SwitchOn()
        {
            bus.SetCpu6809(true);
            cpu6809.Reset();
            bus.SetCpu6809(start6809);
        }

        public CpuStepResult Step()
        {
            var cycles = 0;
            if (Is6809)
            {
                cpu6809.SetIrq(bus.Pet.Irq || bus.Acia.Irq);
                var result = cpu6809.Step();
                cycles = result.Cycles;
                bus.Advance(cycles);
            }
            else
            {
                do
                {
                    cpu6502.SetIrq(bus.Pet.Irq || bus.Acia.Irq);
                    cpu6502.Tick();
                    bus.Advance(1);
                    cycles++;
                }
                while (!cpu6502.InstructionBoundary && !cpu6502.Halted);
            }
            _cycles += cycles;
            return new CpuStepResult(cycles, Halted);
        }

        public CpuSnapshot Capture() => Is6809 ? cpu6809.Capture() with { CpuName = Name } : cpu6502.Capture() with { CpuName = Name };
        public void Restore(CpuSnapshot snapshot) => throw new NotSupportedException("Stan SuperPET przywraca się w całości przez sekcje migawki.");
        public long GetRegister(string name) => Is6809 ? cpu6809.GetRegister(name) : cpu6502.GetRegister(name);
        public void SetRegister(string name, long value) { if (Is6809) cpu6809.SetRegister(name, value); else cpu6502.SetRegister(name, value); }
        public void SetIrq(bool asserted) { cpu6502.SetIrq(asserted); cpu6809.SetIrq(asserted); }
        public void RaiseNmi() { cpu6502.RaiseNmi(); cpu6809.RaiseNmi(); }

        public IReadOnlyDictionary<string, byte[]> CaptureSections() => new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cpu"] = JsonSerializer.SerializeToUtf8Bytes(cpu6502.Capture()),
            ["cpu6809"] = JsonSerializer.SerializeToUtf8Bytes(cpu6809.Capture()),
            ["ram"] = bus.Pet.ReadRamSnapshot(),
            ["bus"] = JsonSerializer.SerializeToUtf8Bytes(bus.Pet.CaptureState()),
            ["superpet"] = JsonSerializer.SerializeToUtf8Bytes(bus.CaptureState()),
        };

        public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
        {
            ArgumentNullException.ThrowIfNull(sections);
            var first = Read<CpuSnapshot>(sections, "cpu");
            var second = Read<CpuSnapshot>(sections, "cpu6809");
            var pet = Read<PetBusState>(sections, "bus");
            var board = Read<SuperPetBusState>(sections, "superpet");
            if (!sections.TryGetValue("ram", out var ram)) throw new ArgumentException("W migawce brakuje RAM.", nameof(sections));
            bus.Pet.WriteRamSnapshot(ram);
            bus.Pet.RestoreState(pet);
            bus.RestoreState(board);
            cpu6502.Restore(first);
            cpu6809.Restore(second);
        }

        private static T Read<T>(IReadOnlyDictionary<string, byte[]> sections, string key) =>
            sections.TryGetValue(key, out var data) && JsonSerializer.Deserialize<T>(data) is { } value
                ? value
                : throw new ArgumentException($"W migawce brakuje sekcji {key}.", nameof(sections));
    }
}
