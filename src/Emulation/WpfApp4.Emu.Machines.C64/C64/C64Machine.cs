using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Serial;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Cia6526;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Devices.VicII;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.C64;

public static class C64Machine
{
    public const string ProfileName = "c64";
    public const int PalClockHz = Cia6526.PalClockHz;
    public const int NtscClockHz = 1_022_727;

    public static BuiltMachine Create(C64RomSet roms, TvStandard region = TvStandard.Pal,
        DiskEmulationMode diskMode = DiskEmulationMode.Hle, ReadOnlyMemory<byte> driveRom = default, SidModel sidModel = SidModel.Mos6581,
        ushort? secondSidAddress = null, C64VicRevision vicRevision = C64VicRevision.Default)
    {
        if (vicRevision != C64VicRevision.Default) throw new ArgumentException("Uproszczony (legacy) VIC-II nie obsługuje rewizji 6567R56A.", nameof(vicRevision));
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        if (!Enum.IsDefined(region)) throw new ArgumentOutOfRangeException(nameof(region));
        if (!Enum.IsDefined(diskMode)) throw new ArgumentOutOfRangeException(nameof(diskMode));
        if (!Enum.IsDefined(sidModel)) throw new ArgumentOutOfRangeException(nameof(sidModel));
        if (secondSidAddress is { } address && !C64Sid.IsSupportedSecondAddress(address))
            throw new ArgumentOutOfRangeException(nameof(secondSidAddress));
        if (diskMode == DiskEmulationMode.Exact1541 && driveRom.Length != Cbm1541DriveMachine.RomSize)
            throw new ArgumentException($"Exact 1541 mode requires a {Cbm1541DriveMachine.RomSize}-byte drive ROM.", nameof(driveRom));

        var regionProfile = C64RegionProfile.For(region);
        var clockHz = regionProfile.ClockHz;
        var keyboard = new C64Keyboard();
        var cia1 = new Cia6526(clockHz);
        var cia2 = new Cia6526(clockHz);
        var userPort = new C64LegacyUserPortAdapter(cia2);
        var sid = new Mos6581Sid(sidModel, clockHz);
        var secondSid = secondSidAddress is null ? null : new Mos6581Sid(sidModel, clockHz);
        var todInputHz = regionProfile.TodInputHz;
        var bus = new C64Banking(roms, keyboard, cia1, cia2, sid, clockHz, todInputHz, secondSid, secondSidAddress);
        var rs232Endpoint = new SerialHostEndpoint();
        var rs232Binding = new C64LegacyRs232Binding(bus, userPort, rs232Endpoint, clockHz);
        var iecBus = new CbmIecBus();
        var disk = new C64DiskDrive(allowG64: diskMode == DiskEmulationMode.Exact1541);
        Cbm1541DriveMachine? exactDrive = null;
        if (diskMode == DiskEmulationMode.Hle) iecBus.Attach(disk);
        bus.IecBus = iecBus;
        bus.IecBinding = new C64IecBinding(cia2, iecBus);
        if (diskMode == DiskEmulationMode.Exact1541)
        {
            var drive = exactDrive = new Cbm1541DriveMachine(driveRom.Span, clockHz);
            disk.ImageChanged += image => { if (image is null) drive.EjectDisk(); else drive.LoadD64(image, writeProtected: !disk.IsWritable); };
            disk.G64ImageChanged += image => { if (image is null) drive.EjectDisk(); else drive.LoadG64(image, writeProtected: !disk.IsWritable); };
            disk.D64FlushRequested += drive.FlushD64;
            bus.ExactDrive = exactDrive;
            _ = new Cbm1541IecBinding(exactDrive, iecBus);
        }
        var vic = new VicII(bus.ReadVicMemory, bus.ReadColorRam, regionProfile.LegacyVicRegion);
        bus.AttachVic(vic);
        var cassette = new CassetteDeck(() => bus.CassetteMotorOn, level => cia1.SetFlag(level), () => bus.CassetteWriteLine, clockHz, supportsTapPlaybackSpeed: true);
        bus.Cassette = cassette;
        var cpu = new C64CpuCore(new Cpu6502(bus), bus, vic, cia1, cia2, disk, exactDrive, diskMode, userPort, rs232Binding);
        var machine = new Machine(cpu, bus, [disk, userPort, rs232Binding], new MachineTiming(clockHz));
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["keyboard"] = keyboard,
            ["cia1"] = cia1,
            ["cia2"] = cia2,
            ["userport"] = userPort,
            ["rs232"] = rs232Endpoint,
            ["iec"] = iecBus,
            ["vic"] = vic,
            ["sid"] = sid,
            ["cassette"] = cassette,
            ["floppy"] = new FloppyDriveSet([disk])
        };
        if (secondSid is not null) devices["sid2"] = secondSid;
        if (exactDrive is not null) devices["drive1541"] = exactDrive;
        return new BuiltMachine(machine, devices);
    }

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

    private sealed class C64CpuCore(Cpu6502 cpu, C64Banking bus, VicII vic, Cia6526 cia1, Cia6526 cia2,
        C64DiskDrive disk, Cbm1541DriveMachine? exactDrive, DiskEmulationMode diskMode, C64LegacyUserPortAdapter userPort,
        C64LegacyRs232Binding rs232Binding) : IDebuggableCpu, IInterruptible
    {
        private bool _cia2Nmi;
        public string Name => "MOS 6510";
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset()
        {
            bus.Reset();
            disk.Reset();
            exactDrive?.Reset();
            userPort.Reset();
            rs232Binding.Reset();
            cpu.Reset();
            _cia2Nmi = false;
        }

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest()) Reset(); // włożenie/wysunięcie kartridża i przycisk Reset: impuls /RESET
            if (cpu.Halted) return new CpuStepResult(0, true);
            var cycles = 0;
            var dmaCycles = 0;
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.Entry && disk.TryLoad(this, bus)) return new CpuStepResult(6, false); // LOAD z D64 zamiast IEC (RTS = 6 cykli)
            if (diskMode == DiskEmulationMode.Hle && cpu.InstructionBoundary && cpu.ProgramCounter == disk.SaveEntryAddress && disk.TrySave(this, bus)) return new CpuStepResult(6, false); // SAVE do D64 zamiast IEC
            do
            {
                cpu.Rdy = dmaCycles == 0 && !vic.BaLow;
                cpu.SetIrq(vic.Irq || cia1.Irq || bus.CartridgeIrq);
                var nmi = cia2.Irq || bus.CartridgeNmi;
                if (nmi && !_cia2Nmi) cpu.RaiseNmi();
                _cia2Nmi = nmi;
                cpu.Tick();
                if (dmaCycles > 0) dmaCycles--;
                else dmaCycles = bus.TakeDmaCycles();
                bus.Advance(1);
                cycles++;
            }
            while (!cpu.InstructionBoundary && !cpu.Halted);
            return new CpuStepResult(cycles, cpu.Halted);
        }

        public CpuSnapshot Capture()
        {
            var snapshot = cpu.Capture();
            return snapshot with { CpuName = Name };
        }

        public void Restore(CpuSnapshot snapshot)
        {
            if (snapshot.CpuName != Name) throw new ArgumentException("Migawka nie pasuje do rdzenia MOS 6510.", nameof(snapshot));
            cpu.Restore(snapshot with { CpuName = cpu.Name });
        }

        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
