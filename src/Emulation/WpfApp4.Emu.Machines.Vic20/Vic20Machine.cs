using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Serial;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>Commodore VIC-20: 6502 + VIC-I (6560 NTSC / 6561 PAL) + 2x VIA 6522 + ROM-y BASIC/KERNAL/znakow.</summary>
public static class Vic20Machine
{
    public const string ProfileName = "vic20";
    public const int PalClockHz = 1_108_404;
    public const int NtscClockHz = 1_022_727;

    public static BuiltMachine Create(Vic20RomSet roms, Vic6560Standard standard = Vic6560Standard.Pal, int ramKb = 5,
        DiskEmulationMode diskMode = DiskEmulationMode.Hle, ReadOnlyMemory<byte> driveRom = default, Vic20RamBlocks? ramBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        if (!Enum.IsDefined(diskMode)) throw new ArgumentOutOfRangeException(nameof(diskMode));
        if (diskMode == DiskEmulationMode.Exact1541 && driveRom.Length != Commodore.Cbm1541DriveMachine.RomSize)
            throw new ArgumentException($"Exact 1541 mode requires a {Commodore.Cbm1541DriveMachine.RomSize}-byte drive ROM.", nameof(driveRom));
        var clockHz = standard == Vic6560Standard.Pal ? PalClockHz : NtscClockHz;
        var keyboard = new Vic20Keyboard(roms.Kernal);
        var bus = new Vic20Bus(roms, keyboard, standard, ramKb, ramBlocks);
        var userPort = new Vic20UserPortAdapter(bus.Via1);
        bus.UserPort = userPort;
        var rs232Endpoint = new Serial.SerialHostEndpoint();
        var rs232Binding = new Vic20Rs232Binding(bus, userPort, rs232Endpoint, clockHz);
        var cpu = new Cpu6502(bus);
        var disk = new Commodore.C64DiskDrive(loadEntry: 0xF549, directoryStart: 0x1001, saveEntry: 0xF675, allowG64: diskMode == DiskEmulationMode.Exact1541); // KERNAL VIC-20: LOAD $F549, SAVE $F675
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
        bus.IecBinding = new Vic20IecBinding(bus, iecBus);
        var tapeSaveCapture = new Vic20TapeSaveCapture(bus);
        var core = new VicCpuCore(cpu, bus, disk, tapeSaveCapture, exactDrive, diskMode, userPort, rs232Binding);
        IDevice[] machineDevices = exactDrive is null ? [disk, userPort, rs232Binding] : [disk, exactDrive, userPort, rs232Binding];
        var machine = new Machine(core, bus, machineDevices, new MachineTiming(clockHz));
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = keyboard,
            ["userport"] = userPort,
            ["rs232"] = rs232Endpoint,
            ["iec"] = iecBus,
            ["cassette"] = bus.Tape,
            ["floppy"] = new WpfApp4.Emu.Devices.Fdc.FloppyDriveSet([disk]),
        };
        if (exactDrive is not null) devices["drive1541"] = exactDrive;
        return new BuiltMachine(machine, devices);
    }

    private sealed class VicCpuCore(Cpu6502 cpu, Vic20Bus bus, Commodore.C64DiskDrive disk, Vic20TapeSaveCapture tapeSaveCapture,
        Commodore.Cbm1541DriveMachine? exactDrive, DiskEmulationMode diskMode, Vic20UserPortAdapter userPort,
        Vic20Rs232Binding rs232Binding) : IDebuggableCpu, IInterruptible, IMachineSnapshot
    {
        private bool _nmi;

        public string Name => "MOS 6502 (VIC-20)";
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
            userPort.Reset();
            rs232Binding.Reset();
            bus.IecBinding?.Reset();
            tapeSaveCapture.Reset();
            _nmi = false;
        }

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest()) Reset(); // wlozenie/wysuniecie kartridza
            if (cpu.Halted) return new CpuStepResult(0, true);
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.Entry && disk.TryLoad(this, bus)) return new CpuStepResult(6, false); // LOAD z D64/PRG zamiast IEC
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.SaveEntryAddress && disk.TrySave(this, bus)) return new CpuStepResult(6, false); // SAVE do D64 zamiast IEC
            var cycles = 0;
            do
            {
                cpu.SetIrq(bus.Irq);
                var nmi = bus.NmiAsserted;
                if (nmi && !_nmi) cpu.RaiseHeldNmi();
                _nmi = nmi;
                cpu.Tick();
                bus.Advance(1);
                bus.IecBinding?.Tick();
                tapeSaveCapture.Observe();
                cycles++;
            }
            while (!cpu.InstructionBoundary && !cpu.Halted);
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuSnapshot Capture() => cpu.Capture() with { CpuName = Name };

        public void Restore(CpuSnapshot snapshot)
        {
            if (snapshot.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do rdzenia VIC-20.", nameof(snapshot));
            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();

        public IReadOnlyDictionary<string, byte[]> CaptureSections() => new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cpu"] = JsonSerializer.SerializeToUtf8Bytes(Capture()),
            ["bus"] = JsonSerializer.SerializeToUtf8Bytes(bus.CaptureState()),
            ["core"] = JsonSerializer.SerializeToUtf8Bytes(new Vic20CoreState(_nmi))
        };

        public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
        {
            var cpuState = Read<CpuSnapshot>(sections, "cpu");
            var busState = Read<Vic20BusState>(sections, "bus");
            var coreState = Read<Vic20CoreState>(sections, "core");
            if (cpuState.CpuName != Name) throw new ArgumentException("Snapshot nie pasuje do CPU VIC-20.", nameof(sections));
            bus.RestoreState(busState);
            Restore(cpuState);
            _nmi = coreState.Nmi;
        }

        private static T Read<T>(IReadOnlyDictionary<string, byte[]> sections, string key) =>
            sections.TryGetValue(key, out var data) ? JsonSerializer.Deserialize<T>(data) ?? throw new ArgumentException($"Pusta sekcja snapshotu: {key}.", nameof(sections))
            : throw new ArgumentException($"Brak sekcji snapshotu: {key}.", nameof(sections));

        private sealed record Vic20CoreState(bool Nmi);
    }

    private sealed class Vic20TapeSaveCapture(Vic20Bus bus)
    {
        private const ushort SaveDispatchVector = 0xFCA8;
        private bool _writing;
        private int[]? _pulses;

        public void Reset()
        {
            _writing = false;
            _pulses = null;
        }

        public void Observe()
        {
            var vector = (ushort)(bus.Read(0x0314) | (bus.Read(0x0315) << 8));
            if (vector == SaveDispatchVector)
            {
                if (!_writing)
                {
                    _pulses = CaptureProgram();
                    _writing = _pulses is not null;
                }
                return;
            }

            if (!_writing) return;
            if (_pulses is not null) bus.Tape.ReplaceSavedPulses(_pulses);
            Reset();
        }

        private int[]? CaptureProgram()
        {
            if (bus.Tape.Mode != WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording || !bus.Tape.IsWritable) return null;
            var headerStart = bus.Read(0xB2) | (bus.Read(0xB3) << 8);
            var start = bus.Read((uint)headerStart + 1) | (bus.Read((uint)headerStart + 2) << 8);
            var end = bus.Read((uint)headerStart + 3) | (bus.Read((uint)headerStart + 4) << 8);
            if (end <= start) return null;

            var header = new byte[192];
            for (var index = 0; index < header.Length; index++) header[index] = bus.Read((uint)headerStart + (uint)index);
            var payload = new byte[end - start];
            for (var index = 0; index < payload.Length; index++) payload[index] = bus.Read((uint)start + (uint)index);
            return Vic20TapeEncoder.Encode(header, payload);
        }
    }
}
