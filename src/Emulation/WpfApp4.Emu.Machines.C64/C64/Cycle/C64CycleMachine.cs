using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.Machines.C64.Cycle;

// perf-reviewed 2026-12-02: DMA stalling liczone tylko przy kartridżu (f3be42b); taktowanie urządzeń per cykl tylko gdy kartridż lub aktywna kaseta (627c1f7). Bez liczb w commitach.
/// <summary>
/// C64 na zaimportowanych ukladach cyklowych (VIC-II PAL 6569 albo NTSC 6567R8 + 2x CIA 6526): VIC taktuje maszyne cykl po cyklu
/// (BA/AEC, badline'y, sprite DMA), a kazdy cykl obejmuje tez CIA, SID, klawiature, kasete i kartridz.
/// </summary>
public static class C64CycleMachine
{
    public const string ProfileName = "c64";
    public const int PalClockHz = 985_248;
    public const int NtscClockHz = 1_022_727;

    /// <summary>Creates a small in-source KERNAL image that displays HELLO without third-party ROMs.</summary>
    public static C64RomSet CreateTestRoms()
    {
        byte[] program =
        [
            0xA9, 0x08, 0x8D, 0x00, 0x04,       // $E000: LDA #$08 ; STA $0400 ('H')
            0xA9, 0x05, 0x8D, 0x01, 0x04,       // $E005: LDA #$05 ; STA $0401 ('E')
            0xA9, 0x0C, 0x8D, 0x02, 0x04,       // $E00A: LDA #$0C ; STA $0402 ('L')
            0x8D, 0x03, 0x04,                   // $E00F: STA $0403 ('L')
            0xA9, 0x0F, 0x8D, 0x04, 0x04,       // $E012: LDA #$0F ; STA $0404 ('O')
            0xA9, 0x01,                         // $E017: LDA #$01 (White)
            0x8D, 0x00, 0xD8,                   // $E019: STA $D800
            0x8D, 0x01, 0xD8,                   // $E01C: STA $D801
            0x8D, 0x02, 0xD8,                   // $E01F: STA $D802
            0x8D, 0x03, 0xD8,                   // $E022: STA $D803
            0x8D, 0x04, 0xD8,                   // $E025: STA $D804
            0xA9, 0x02, 0x8D, 0x20, 0xD0,       // $E028: LDA #$02 ; STA $D020 (Border = Red)
            0xA9, 0x06, 0x8D, 0x21, 0xD0,       // $E02D: LDA #$06 ; STA $D021 (Background = Blue)
            0xA9, 0xC8, 0x8D, 0x16, 0xD0,       // $E032: LDA #$C8 ; STA $D016 (40 columns)
            0xA9, 0x16, 0x8D, 0x18, 0xD0,       // $E037: LDA #$16 ; STA $D018 (Screen $0400, Chargen $1800)
            0xA9, 0x1B, 0x8D, 0x11, 0xD0,       // $E03C: LDA #$1B ; STA $D011 (Screen ON, 25 rows)
            0x4C, 0x41, 0xE0                    // $E041: JMP $E041
        ];
        return CreateTestRoms(program);
    }

    public static C64RomSet CreateTestRoms(ReadOnlySpan<byte> program, ushort irqVector = 0xE000, ushort nmiVector = 0xE000)
    {
        var basic = new byte[C64RomSet.BasicSize];
        var kernal = new byte[C64RomSet.KernalSize];
        var chargen = new byte[C64RomSet.ChargenSize];
        Array.Fill(basic, (byte)0xFF);
        Array.Fill(kernal, (byte)0xFF);
        Array.Fill(chargen, (byte)0x00);
        WriteTestGlyph(chargen, 8, [0x81, 0x81, 0x81, 0xFF, 0x81, 0x81, 0x81, 0x00]); // H
        WriteTestGlyph(chargen, 5, [0xFF, 0x80, 0x80, 0xFC, 0x80, 0x80, 0xFF, 0x00]); // E
        WriteTestGlyph(chargen, 12, [0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0xFF, 0x00]); // L
        WriteTestGlyph(chargen, 15, [0x7E, 0x81, 0x81, 0x81, 0x81, 0x81, 0x7E, 0x00]); // O
        program.CopyTo(kernal);
        WriteVector(kernal, 0x1FFA, nmiVector);
        WriteVector(kernal, 0x1FFC, 0xE000);
        WriteVector(kernal, 0x1FFE, irqVector);
        return new C64RomSet(basic, kernal, chargen);
    }

    private static void WriteTestGlyph(byte[] chargen, int code, ReadOnlySpan<byte> rows) => rows.CopyTo(chargen.AsSpan(2048 + (code * 8), 8));

    private static void WriteVector(byte[] kernal, int offset, ushort address)
    {
        kernal[offset] = (byte)address;
        kernal[offset + 1] = (byte)(address >> 8);
    }
    public static BuiltMachine Create(C64RomSet roms, DiskEmulationMode diskMode = DiskEmulationMode.Hle,
        ReadOnlyMemory<byte> driveRom = default, SidModel sidModel = SidModel.Mos6581, ushort? secondSidAddress = null,
        TvStandard region = TvStandard.Pal, C64VicRevision vicRevision = C64VicRevision.Default,
        C64SerialInterface serialInterface = C64SerialInterface.UserPort, bool wiC64 = false,
        Cia6526Revision ciaRevision = Cia6526Revision.Mos6526)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        if (!Enum.IsDefined(serialInterface)) throw new ArgumentOutOfRangeException(nameof(serialInterface));
        if (wiC64 && serialInterface is C64SerialInterface.UserPort or C64SerialInterface.Up9600)
            throw new ArgumentException("WiC64 wymaga wolnego portu użytkownika.", nameof(serialInterface));
        if (!Enum.IsDefined(diskMode)) throw new ArgumentOutOfRangeException(nameof(diskMode));
        if (!Enum.IsDefined(sidModel)) throw new ArgumentOutOfRangeException(nameof(sidModel));
        if (!Enum.IsDefined(region)) throw new ArgumentOutOfRangeException(nameof(region));
        if (!Enum.IsDefined(ciaRevision)) throw new ArgumentOutOfRangeException(nameof(ciaRevision));
        if (secondSidAddress is { } address && !C64Sid.IsSupportedSecondAddress(address))
            throw new ArgumentOutOfRangeException(nameof(secondSidAddress));
        if (diskMode == DiskEmulationMode.Exact1541 && driveRom.Length != Cbm1541DriveMachine.RomSize)
            throw new ArgumentException($"Exact 1541 mode requires a {Cbm1541DriveMachine.RomSize}-byte drive ROM.", nameof(driveRom));
        var regionProfile = C64RegionProfile.For(region, vicRevision);
        var clockHz = regionProfile.ClockHz;
        var systemClock = regionProfile.SystemClock;
        var vicProfile = regionProfile.VicProfile;
        var borderGeometry = regionProfile.BorderGeometry;
        var keyboard = new C64Keyboard();
        var cia1 = new Cia6526(systemClock) { Revision = ciaRevision };
        var cia2 = new Cia6526(systemClock) { Revision = ciaRevision };
        var userPort = new C64CycleUserPortAdapter(cia2, clockHz);
        userPort.SetWiC64Attached(wiC64);
        var sid = new Mos6581Sid(sidModel, clockHz);
        var secondSid = secondSidAddress is null ? null : new Mos6581Sid(sidModel, clockHz);
        var bus = new C64CycleBus(roms, keyboard, cia1, cia2, sid, secondSid, secondSidAddress, vicProfile, borderGeometry);
        // The user port variants get a serial device here; the SwiftLink and Turbo232 values put an ACIA in a cartridge below.
        var serial = serialInterface is C64SerialInterface.UserPort or C64SerialInterface.Up9600
            ? new C64UserPortSerial(userPort, cia1, cia2, clockHz, up9600: serialInterface == C64SerialInterface.Up9600)
            : null;
        var expansionAcia = serialInterface is C64SerialInterface.SwiftLinkDe or C64SerialInterface.SwiftLinkDf
            or C64SerialInterface.Turbo232De or C64SerialInterface.Turbo232Df
            ? new Mos6551(new SerialHostEndpoint(), clockHz, crystalMultiplier: 2)
            : null;
        var iecBus = new CbmIecBus();
        var disk = new C64DiskDrive(allowG64: diskMode == DiskEmulationMode.Exact1541);
        Cbm1541DriveMachine? exactDrive = null;
        if (diskMode == DiskEmulationMode.Hle) iecBus.Attach(disk);
        var iecBinding = new C64CycleIecBinding(cia2, iecBus);
        if (diskMode == DiskEmulationMode.Exact1541)
        {
            var drive = exactDrive = new Cbm1541DriveMachine(driveRom.Span, clockHz);
            disk.ImageChanged += image => { if (image is null) drive.EjectDisk(); else drive.LoadD64(image, writeProtected: !disk.IsWritable); };
            disk.G64ImageChanged += image => { if (image is null) drive.EjectDisk(); else drive.LoadG64(image, writeProtected: !disk.IsWritable); };
            disk.D64FlushRequested += drive.FlushD64;
            _ = new Cbm1541IecBinding(exactDrive, iecBus);
        }
        var vicRegisters = new C64VicIIRegisters();
        bus.AttachVic(vicRegisters);
        var cpu = new Cpu6502(bus);
        var hostCpu = new HostCpu(cpu, bus);
        var host = new C64CycleHost(hostCpu, bus);
        var cias = new C64CiaPair(cia1, cia2, host);
        keyboard.RestoreChanged += pressed => host.SetRestoreKeyPressed(pressed);
        var raster = new C64VicIIPalRasterScheduler(host, bank: C64CiaVicBank.FromPortAPins(cia2.PortAPins),
            screenMatrixBase: 0x0400, characterBase: 0x1000, d011: 0, registers: vicRegisters, dynamicBases: true, profile: vicProfile);
        cia2.PortAPinsChanged += pins => raster.Bank = C64CiaVicBank.FromPortAPins(pins);
        var capture = new C64VicIILiveFrameCapture(raster, vicRegisters, borderGeometry);

        var cassette = new CassetteDeck(() => bus.CassetteMotorOn, level => cia1.SetFlagPin(level), () => bus.CassetteWriteLine, clockHz, supportsTapPlaybackSpeed: true);
        bus.Cassette = cassette;
        if (expansionAcia is not null)
        {
            bool turbo = serialInterface is C64SerialInterface.Turbo232De or C64SerialInterface.Turbo232Df;
            bool io2 = serialInterface is C64SerialInterface.SwiftLinkDf or C64SerialInterface.Turbo232Df;
            bus.Insert(new SwiftLinkCartridge(expansionAcia, io2, turbo));
        }
        var core = new CycleCpuCore(cpu, hostCpu, bus, raster, cias, capture, disk, iecBinding, exactDrive, diskMode, host, serial,
            sid, secondSid, cia1, cia2, userPort);
        var machine = new Machine(core, bus, [disk, userPort], new MachineTiming(clockHz));
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["userport"] = userPort,
            ["keyboard"] = keyboard,
            ["sid"] = sid,
            ["iec"] = iecBus,
            ["cassette"] = cassette,
            ["floppy"] = new FloppyDriveSet([disk])
        };
        if (serial is not null) devices["serial-line"] = serial;
        if (expansionAcia is not null) devices["serial-line"] = expansionAcia;
        if (secondSid is not null) devices["sid2"] = secondSid;
        if (exactDrive is not null) devices["drive1541"] = exactDrive;
        return new BuiltMachine(machine, devices);
    }

    /// <summary>Adapter 6502 z projektu na CPU widziany przez host cykli: RDY wstrzymuje odczyty, linie IRQ/NMI.</summary>
    private sealed class HostCpu(Cpu6502 cpu, C64CycleBus bus) : IC64HostCpu
    {
        private bool _nmiHigh = true;

        public bool DmaStalling;

        public ushort ProgramCounter => (ushort)cpu.ProgramCounter;
        public Mos6502BusTransfer? LastBusTransfer { get; private set; }

        public Mos6502TickResult Tick(bool rdyHigh, bool aecHigh)
        {
            // AEC nisko = VIC wlada phi2; w tym profilu zawsze towarzyszy mu RDY nisko, wiec procesor i tak stoi na odczycie.
            cpu.Rdy = rdyHigh && !DmaStalling;
            bus.BaLow = !rdyHigh;
            var cycle = cpu.Tick();
            bus.BaLow = false;
            LastBusTransfer = new Mos6502BusTransfer((ushort)cycle.Address, cycle.IsWrite, cycle.Value, Mos6502TickResult.Advanced);
            return cpu.Halted ? Mos6502TickResult.Halted : Mos6502TickResult.Advanced;
        }

        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);

        public void SetNmiPinHigh(bool high)
        {
            if (_nmiHigh && !high) cpu.RaiseHeldNmi(); // NMI reaguje na zbocze opadajace
            _nmiHigh = high;
        }
    }

    private sealed class CycleCpuCore(Cpu6502 cpu, HostCpu hostCpu, C64CycleBus bus, C64VicIIPalRasterScheduler raster, C64CiaPair cias,
        C64VicIILiveFrameCapture capture, C64DiskDrive disk, C64CycleIecBinding iecBinding,
        Cbm1541DriveMachine? exactDrive, DiskEmulationMode diskMode, C64CycleHost host, C64UserPortSerial? serial,
        Mos6581Sid sid, Mos6581Sid? secondSid, Cia6526 cia1, Cia6526 cia2, C64CycleUserPortAdapter userPort) : IDebuggableCpu, IInterruptible, IMachineSnapshot
    {
        private C64VicIIFrame? _published;

        public string MachineKey => ProfileName;

        public string Name => "MOS 6510";
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset()
        {
            bus.Reset();
            cpu.Reset();
            // The line levels of an ejected cartridge must not outlive it; an inserted one reasserts on the next cycle.
            host.SetNmiSource(C64NmiSource.Cartridge, false);
            host.SetIrqSource(C64InterruptSource.Cartridge, false);
            disk.Reset();
            iecBinding.Reset();
            serial?.Reset();
            userPort.WiC64?.Reset();
            disk.Reset();
            exactDrive?.Reset();
        }

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest()) Reset();
            if (cpu.Halted) return new CpuStepResult(0, true);
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.Entry && disk.TryLoad(this, bus)) return new CpuStepResult(6, false); // LOAD z D64 zamiast IEC
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.SaveEntryAddress && disk.TrySave(this, bus)) return new CpuStepResult(6, false); // SAVE do D64 zamiast IEC
            var cycles = 0;
            var dmaCycles = 0;
            var perCycleDevices = bus.HasCartridge || bus.IsCassetteActive;
            do
            {
                var result = raster.Tick();   // VIC: fetch i takt procesora przez host cykli
                if (bus.HasCartridge)
                {
                    if (dmaCycles > 0) dmaCycles--;
                    else dmaCycles = bus.TakeDmaCycles();
                    hostCpu.DmaStalling = dmaCycles > 0;
                    cias.Tick();
                    host.SetIrqSource(C64InterruptSource.Cartridge, bus.CartridgeIrq);
                    host.SetNmiSource(C64NmiSource.Cartridge, bus.CartridgeNmi);
                }
                else
                {
                    if (dmaCycles > 0)
                    {
                        dmaCycles = 0;
                        hostCpu.DmaStalling = false;
                    }
                    cias.Tick();
                }
                serial?.Advance(1);
                userPort.WiC64?.Advance(1);
                if (perCycleDevices) bus.Advance(1);
                // The cartridge may have raised NMI in this Advance. Sampling again here keeps the edge when the next
                // cycle's CPU read clears the source before the sample above runs.
                if (bus.HasCartridge) host.SetNmiSource(C64NmiSource.Cartridge, bus.CartridgeNmi);
                iecBinding.Advance();
                exactDrive?.Advance(1);
                capture.Observe(result);
                if (capture.LatestFrame is { } frame && !ReferenceEquals(frame, _published))
                {
                    _published = frame;
                    bus.PublishFrame(frame);
                }
                cycles++;
            }
            while ((!cpu.InstructionBoundary || dmaCycles > 0) && !cpu.Halted);
            if (!perCycleDevices)
            {
                bus.Advance(cycles);
                if (bus.HasCartridge) host.SetNmiSource(C64NmiSource.Cartridge, bus.CartridgeNmi);
            }
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuSnapshot Capture() => cpu.Capture() with { CpuName = Name };

        public void Restore(CpuSnapshot snapshot)
        {
            if (snapshot.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do rdzenia MOS 6510.", nameof(snapshot));
            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();

        public IReadOnlyDictionary<string, byte[]> CaptureSections()
        {
            if (userPort.WiC64 is not null) throw new InvalidOperationException("Nie można zapisać stanu z podłączonym WiC64.");
            var sections = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["cpu"] = JsonSerializer.SerializeToUtf8Bytes(Capture()),
                ["bus"] = JsonSerializer.SerializeToUtf8Bytes(bus.CaptureState()),
                ["cia1"] = JsonSerializer.SerializeToUtf8Bytes(cia1.CaptureState()),
                ["cia2"] = JsonSerializer.SerializeToUtf8Bytes(cia2.CaptureState()),
                ["vic"] = JsonSerializer.SerializeToUtf8Bytes(raster.CaptureState()),
                ["host"] = JsonSerializer.SerializeToUtf8Bytes(host.CaptureState()),
                ["sid"] = sid.SerializeState(),
                ["core"] = JsonSerializer.SerializeToUtf8Bytes(new CycleCoreState(hostCpu.DmaStalling))
            };
            if (secondSid is not null) sections["sid2"] = secondSid.SerializeState();
            if (bus.Cartridge is ReuCartridge reu) sections["reu"] = reu.SerializeState();
            return sections;
        }

        public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
        {
            ArgumentNullException.ThrowIfNull(sections);
            if (userPort.WiC64 is not null) throw new InvalidOperationException("Nie można wczytać stanu z podłączonym WiC64.");
            var cpuState = Read<CpuSnapshot>(sections, "cpu");
            var busState = Read<C64CycleBusState>(sections, "bus");
            var cia1State = Read<Cia6526State>(sections, "cia1");
            var cia2State = Read<Cia6526State>(sections, "cia2");
            var vicState = Read<C64VicIIState>(sections, "vic");
            var hostState = Read<C64CycleHostState>(sections, "host");
            var coreState = Read<CycleCoreState>(sections, "core");
            var sidState = Read<Mos6581SidState>(sections, "sid");
            var sid2State = secondSid is null ? null : Read<Mos6581SidState>(sections, "sid2");
            if ((secondSid is null) != !sections.ContainsKey("sid2")) throw new ArgumentException("Migawka nie pasuje do konfiguracji SID.", nameof(sections));
            var reuState = sections.ContainsKey("reu") ? Read<ReuCartridgeState>(sections, "reu") : null;

            bus.ValidateState(busState);
            if (reuState is not null) ReuCartridge.ValidateStateSnapshot(reuState);
            cia1.ValidateState(cia1State); cia2.ValidateState(cia2State);
            raster.ValidateState(vicState); host.ValidateState(hostState);
            sid.ValidateState(sidState);
            if (secondSid is not null) secondSid.ValidateState(sid2State!);
            if (cpuState.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do CPU C64 cycle.", nameof(sections));

            // The serial port is not in the snapshot: a frame or queued byte from before the load must not survive it.
            serial?.Reset();
            if (reuState is null)
            {
                if (bus.Cartridge is ReuCartridge) bus.Eject();
            }
            else if (bus.Cartridge is ReuCartridge existingReu && existingReu.SizeKb == reuState.SizeKb)
            {
                existingReu.RestoreState(reuState);
            }
            else
            {
                var reu = new ReuCartridge(reuState.SizeKb);
                reu.RestoreState(reuState);
                bus.Insert(reu);
            }
            bus.RestoreState(busState);
            cia1.RestoreState(cia1State); cia2.RestoreState(cia2State);
            sid.RestoreState(sidState);
            if (secondSid is not null) secondSid.RestoreState(sid2State!);
            raster.RestoreState(vicState);
            raster.Bank = C64CiaVicBank.FromPortAPins(cia2.PortAPins);
            host.RestoreState(hostState);
            Restore(cpuState);
            hostCpu.DmaStalling = coreState.DmaStalling;
            cias.RefreshIrqLine();
            _published = null;
        }

        private static T Read<T>(IReadOnlyDictionary<string, byte[]> sections, string key) =>
            sections.TryGetValue(key, out var data) ? JsonSerializer.Deserialize<T>(data) ?? throw new ArgumentException($"Pusta sekcja migawki: {key}.", nameof(sections))
            : throw new ArgumentException($"Brak sekcji migawki: {key}.", nameof(sections));

        private sealed record CycleCoreState(bool DmaStalling);
    }
}
