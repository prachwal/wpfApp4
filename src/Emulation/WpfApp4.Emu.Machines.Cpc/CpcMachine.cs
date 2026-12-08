using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>Składa Amstrada CPC 464/6128: Z80 4 MHz, Gate Array + CRTC, PPI, AY, klawiatura, magnetofon; w 6128 (i 464 z DDI-1) µPD765 z napędami.</summary>
public static class CpcMachine
{
    public const long ClockHz = 4_000_000;

    /// <param name="ddi1">Stacja DDI-1 w 464 (µPD765 + AMSDOS jako ROM 7); 6128 ma ją zawsze.</param>
    /// <param name="drives">Liczba napędów (1: A:, 2: A: i B:); bez kontrolera ignorowana.</param>
    /// <param name="diskImagePath">Obraz DSK włożony do A: przy starcie (opcjonalny).</param>
    public static BuiltMachine Create(CpcModel model, byte[] rom32k, byte[]? amsdos = null, bool fiftyHz = true,
        bool ddi1 = false, int drives = 1, string? diskImagePath = null, bool diskWritable = false, CpcPrinter? printer = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var memory = new CpcMemory(rom32k, model.RamKb, amsdos);
        var keyboard = new CpcKeyboard();
        var fdc = model.HasFloppy || ddi1 ? new Fdc765(drives, ClockHz, FdcTransferMode.Pio) : null;
        printer ??= new CpcPrinter();
        var bus = new CpcBus(memory, keyboard, fiftyHz, fdc, printer);
        var cpu = new CpuZ80(bus, bus);
        var core = new CpcCpuCore(model, cpu, bus);
        bus.AttachCpu(core);
        var machine = new Machine(core, bus, [bus], new MachineTiming(ClockHz), continueWhenHalted: true, deviceBatchCycles: 64);
        machine.Reset();
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = keyboard,
            ["cassette"] = bus.Cassette,
            ["ay"] = bus.Ay,
            ["printer"] = printer,
        };
        if (fdc is not null)
        {
            var floppies = Enumerable.Range(0, fdc.DriveCount).Select(i => new CpcFloppyDrive(fdc, i, i == 0 ? "A" : "B")).ToArray();
            if (diskImagePath is not null) floppies[0].Insert(diskImagePath, diskWritable);
            devices["floppy"] = new FloppyDriveSet(floppies);
        }
        return new BuiltMachine(machine, devices);
    }

    /// <summary>
    /// Z80 w CPC: Gate Array wstrzymuje procesor (WAIT) tak, że każda instrukcja trwa wielokrotność 4 T – krok zaokrąglany w górę do 4 T.
    /// Przyjęcie przerwania przez Z80 potwierdza je w Gate Array.
    /// </summary>
    // ponytail: przybliżenie "NOP-time" dla całej instrukcji; dokładne WAIT per dostęp do pamięci/portu, gdy demo tego wymaga.
    /// <summary>Migawka: sekcje cpu (rdzeń Z80), ram (surowe 64/128 KB), rom (nakładki i bank górnego ROM-u), ga, crtc, ay, ppi. Stan FDC nie jest zapisywany (migawka między poleceniami).</summary>
    private sealed class CpcCpuCore : IDebuggableCpu, IInterruptible, IMachineSnapshot
    {
        private readonly CpcModel _model;
        private readonly CpuZ80 _cpu;
        private readonly CpcBus _bus;
        private long _totalCycles;

        public CpcCpuCore(CpcModel model, CpuZ80 cpu, CpcBus bus)
        {
            _model = model;
            _cpu = cpu;
            _bus = bus;
            cpu.InterruptAcknowledged += bus.GateArray.AcknowledgeInterrupt;
        }

        public string Name => _cpu.Name;
        public string MachineKey => _model.Key;
        public long TotalCycles => _totalCycles;
        public bool Halted => _cpu.Halted;
        public uint ProgramCounter => _cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => _cpu.Registers;

        public void Reset()
        {
            _cpu.Reset();
            _totalCycles = 0;
        }

        public CpuStepResult Step()
        {
            var step = _cpu.Step();
            var cycles = (step.Cycles + 3) & ~3;
            _totalCycles += cycles;
            return step with { Cycles = cycles };
        }

        public CpuSnapshot Capture() => _cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => _cpu.Restore(snapshot);

        public IReadOnlyDictionary<string, byte[]> CaptureSections()
        {
            var memory = _bus.Memory;
            var crtc = _bus.Crtc;
            var ay = _bus.Ay;
            return new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["cpu"] = JsonSerializer.SerializeToUtf8Bytes(Capture()),
                ["ram"] = (byte[])memory.Ram.Clone(),
                ["rom"] = JsonSerializer.SerializeToUtf8Bytes(new RomState(memory.LowerRomEnabled, memory.UpperRomEnabled, memory.UpperRom, memory.RamConfiguration)),
                ["ga"] = JsonSerializer.SerializeToUtf8Bytes(_bus.GateArray.CaptureState()),
                ["crtc"] = JsonSerializer.SerializeToUtf8Bytes(new CrtcState(crtc.SelectedRegister, crtc.RegisterValues)),
                ["ay"] = JsonSerializer.SerializeToUtf8Bytes(new AyState(ay.SelectedRegister, Enumerable.Range(0, 16).Select(i => ay.ReadRegister(i)).ToArray())),
                ["ppi"] = JsonSerializer.SerializeToUtf8Bytes(new PpiState(_bus.Ppi.PortA, _bus.Ppi.PortC)),
            };
        }

        public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
        {
            var memory = _bus.Memory;
            if (!sections.TryGetValue("ram", out var ram)) throw new ArgumentException("Brak sekcji snapshotu: ram.", nameof(sections));
            if (ram.Length != memory.Ram.Length) throw new ArgumentException("Snapshot ma inny rozmiar RAM niż maszyna.", nameof(sections));
            var rom = Read<RomState>(sections, "rom");
            memory.LowerRomEnabled = rom.Lower;
            memory.UpperRomEnabled = rom.Upper;
            memory.UpperRom = rom.UpperRom;
            memory.SetRamConfiguration(rom.RamConfiguration);
            ram.CopyTo(memory.Ram, 0);
            _bus.GateArray.RestoreState(Read<CpcGateArray.GateArrayState>(sections, "ga"));
            var crtc = Read<CrtcState>(sections, "crtc");
            for (var i = 0; i < crtc.Registers.Length; i++)
            {
                _bus.Crtc.Write(0, (byte)i);
                _bus.Crtc.Write(1, crtc.Registers[i]);
            }
            _bus.Crtc.Write(0, crtc.Selected);
            var ay = Read<AyState>(sections, "ay");
            for (var i = 0; i < ay.Registers.Length; i++) _bus.Ay.WriteRegister(i, ay.Registers[i]);
            _bus.Ay.Out(0, ay.Selected);
            var ppi = Read<PpiState>(sections, "ppi");
            _bus.Ppi.Write(0, ppi.PortA);
            _bus.Ppi.Write(2, (byte)(ppi.PortC & 0x3F)); // bity 7-6 (funkcja PSG) pominięte: rejestry AY są już przywrócone, a zapis funkcji powtórzyłby akcję
            var cpuState = Read<CpuSnapshot>(sections, "cpu");
            if (cpuState.CpuName != Name) throw new ArgumentException("Snapshot nie pasuje do rdzenia Z80 CPC.", nameof(sections));
            Restore(cpuState);
        }

        private static T Read<T>(IReadOnlyDictionary<string, byte[]> sections, string key) =>
            sections.TryGetValue(key, out var data) ? JsonSerializer.Deserialize<T>(data) ?? throw new ArgumentException("Pusta sekcja snapshotu: " + key + ".", nameof(sections))
            : throw new ArgumentException("Brak sekcji snapshotu: " + key + ".", nameof(sections));
        public long GetRegister(string name) => _cpu.GetRegister(name);
        public void SetRegister(string name, long value) => _cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => _cpu.SetIrq(asserted);
        public void RaiseNmi() => _cpu.RaiseNmi();
    }

    private sealed record RomState(bool Lower, bool Upper, byte UpperRom, int RamConfiguration);
    private sealed record CrtcState(byte Selected, byte[] Registers);
    private sealed record AyState(byte Selected, byte[] Registers);
    private sealed record PpiState(byte PortA, byte PortC);
}
