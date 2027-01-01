using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C128;

/// <summary>Commodore 128 with a shared bus, two processors, VIC-IIe, VDC, CIA and SID.</summary>
public sealed class C128Machine : IC64HostMemory, ICiaPortInputSource, IAudioStreamSource, IJoystickInput, IDisposable
{
    public const int ClockHz = 985248;
    private readonly Cpu6502 _mos;
    private readonly CpuZ80 _z80;
    private readonly Cia6526 _cia1 = new(CiaSystemClock.Pal), _cia2 = new(CiaSystemClock.Pal);
    private readonly C64VicIIRegisters _vic = new();
    private readonly Mos6581Sid _sid = new(clockHz: ClockHz);
    private readonly C64Keyboard _keyboard = new();
    private readonly CbmIecBus _iec = new();
    private readonly C64DiskDrive _disk = new();
    private readonly C128DriveSlot[] _drives;
    private readonly byte[] _color = new byte[0x800];
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly long[] _extendedKeyUntil = new long[24];
    private readonly C128CpuHost _cpuHost;
    private readonly C64CycleHost _host;
    private readonly C64VicIIPalRasterScheduler _raster;
    private readonly C64VicIILiveFrameCapture _capture;
    private ICbmIecDevice? _printer;
    private C64VicIIFrame? _frame;
    private long _cycles;
    private int _z80HalfCycle;
    private byte _extendedScan = 0xFF;
    private bool _runningZ80, _fast, _mosStarted;

    public C128Machine(C128Roms roms, byte[]? driveRom = null)
    {
        Bus = new(roms);
        Vdc = new();
        _mos = new(Bus);
        Cassette = new(() => (Bus.ProcessorPins & 0x20) == 0, level => _cia1.SetFlagPin(level),
            () => (Bus.ProcessorPins & 8) != 0, ClockHz);
        Bus.Cassette = Cassette;
        _z80 = new(new Z80Bus(Bus), Bus);
        _cpuHost = new(_mos, () => !_runningZ80);
        _host = new(_cpuHost, this);
        _raster = new(_host, 0, 0x0400, 0x1000, registers: _vic, dynamicBases: true);
        _capture = new(_raster, _vic, C64VicIIBorderGeometry.Pal6569);
        Bus.ReadIo = ReadIo;
        Bus.WriteIo = WriteIo;
        _cia1.AddInputSource(this);
        _cia1.IrqLineChanged += active => _host.SetIrqSource(C64InterruptSource.Cia1, active);
        _cia2.IrqLineChanged += active => _host.SetNmiSource(C64NmiSource.Cia2, active);
        _keyboard.RestoreChanged += active => _host.SetRestoreKeyPressed(active);
        _cia2.PortAPinsChanged += pins =>
        {
            _raster.Bank = C64CiaVicBank.FromPortAPins(pins);
            _iec.SetHostAtn((pins & 8) == 0);
            _iec.SetHostClock((pins & 0x10) == 0);
            _iec.SetHostData((pins & 0x20) == 0);
        };
        UserPort = new C64CycleUserPortAdapter(_cia2, ClockHz);
        SerialPort = new C64UserPortSerial(UserPort, _cia1, _cia2, ClockHz, up9600: false);
        _drives =
        [
            new C128DriveSlot(8, _cia1, _iec, Bus, _disk),
            new C128DriveSlot(9, _cia1, _iec, Bus),
            new C128DriveSlot(10, _cia1, _iec, Bus),
            new C128DriveSlot(11, _cia1, _iec, Bus)
        ];
        ConfigureDrive(0, driveRom is not null ? C128DriveType.Physical1571 : C128DriveType.Hle1541, driveRom);
        Reset();
    }

    public C128Bus Bus { get; }
    public C128Vdc Vdc { get; }
    public C64Keyboard Keyboard => _keyboard;
    public C64CycleUserPortAdapter UserPort { get; }
    public C64UserPortSerial SerialPort { get; }
    public CbmIecBus Iec => _iec;
    public C64DiskDrive Disk => _disk;
    public C128PhysicalDrive? PhysicalDrive => _drives[0].Physical1571;
    public IReadOnlyList<C128DriveSlot> Drives => _drives;
    public CassetteDeck Cassette { get; }
    public bool Display80 { get => Bus.ColumnKey80; set => Bus.ColumnKey80 = value; }
    public bool Z80Active => _runningZ80;
    public IDebuggableCpu ActiveCpu => _runningZ80 ? _z80 : _mos;
    public int SampleRate => _sid.SampleRate;
    public int ReadSamples(Span<short> destination) => _sid.ReadSamples(destination);
    public int JoystickPorts => 2;
    public void SetExtendedKey(C128ExtendedKey key, bool pressed)
    {
        if (!Enum.IsDefined(key)) throw new ArgumentOutOfRangeException(nameof(key));
        _extendedKeyUntil[(int)key] = pressed ? long.MaxValue : 0;
    }

    public void PressExtendedKey(C128ExtendedKey key)
    {
        if (!Enum.IsDefined(key)) throw new ArgumentOutOfRangeException(nameof(key));
        _extendedKeyUntil[(int)key] = _cycles + 100_000;
    }
    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        _joysticks[port - 1] = buttons;
    }
    public JoystickButtons GetJoystick(int port) => port is < 1 or > 2
        ? throw new ArgumentOutOfRangeException(nameof(port)) : _joysticks[port - 1];
    public (int Width, int Height) DisplaySize => Display80 ? (C128Vdc.Width, C128Vdc.Height) : (384, 272);
    public long FrameVersion => _cycles / 19656;

    /// <summary>Attaches or replaces an IEC printer device (pass null to detach).</summary>
    public void AttachPrinter(ICbmIecDevice? printer)
    {
        if (_printer is not null)
        {
            _iec.Detach(_printer.PrimaryAddress);
            _printer = null;
        }
        if (printer is not null)
        {
            _printer = printer;
            _iec.Attach(printer);
        }
    }

    /// <summary>Configures one of the 4 IEC drive slots (#8–#11, slotIndex 0–3).</summary>
    public void ConfigureDrive(int slotIndex, C128DriveType type, byte[]? rom = null)
    {
        if ((uint)slotIndex >= (uint)_drives.Length)
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        _drives[slotIndex].Configure(type, rom);
        if (!HasAnyPhysicalDrive && _iec.IsLineLevelMode)
            _iec.DisableLineLevelMode();
    }

    private bool HasAnyPhysicalDrive
    {
        get
        {
            for (int i = 0; i < _drives.Length; i++)
            {
                if (_drives[i].HasPhysicalDrive) return true;
            }
            return false;
        }
    }

    public void Reset(bool clearRam = false)
    {
        Bus.Reset(clearRam);
        _runningZ80 = true;
        _mosStarted = false;
        _fast = false;
        _cycles = 0;
        _z80HalfCycle = 0;
        _extendedScan = 0xFF;
        Array.Clear(_extendedKeyUntil);
        Array.Clear(_color);
        _cia1.Reset(); _cia2.Reset(); _vic.Reset(); _sid.Reset(); _keyboard.Reset(); _disk.Reset(); _iec.Reset(); Cassette.Reset();
        UserPort.Reset();
        SerialPort.Reset();
        for (int i = 0; i < _drives.Length; i++) _drives[i].Reset();
        _mos.Reset(); _z80.Reset();
        _raster.Bank = 0;
        _capture.Restart();
        _frame = null;
        Vdc.Restore(new(new byte[37], new byte[0x4000], 0, 0));
    }

    /// <summary>Runs one instruction. CPU ownership changes only at an instruction boundary.</summary>
    public CpuStepResult Step()
    {
        if (!HasAnyPhysicalDrive && !_runningZ80 && Bus.C64Mode && _mos.InstructionBoundary)
        {
            uint pc = _mos.ProgramCounter;
            for (int i = 0; i < _drives.Length; i++)
            {
                if (_drives[i].HleDrive is { } hle
                    && ((pc == hle.Entry && hle.TryLoad(_mos, Bus))
                        || (pc == hle.SaveEntryAddress && hle.TrySave(_mos, Bus))))
                {
                    for (int c = 0; c < 6; c++) TickDevices();
                    return new(6, false);
                }
            }
        }
        int cycles = 0;
        if (_runningZ80)
        {
            var result = _z80.Step();
            // Preserve the half 1 MHz tick from odd Z80 T-state counts across instructions.
            int halfCycles = result.Cycles + _z80HalfCycle;
            cycles = Math.Max(1, halfCycles / 2);
            _z80HalfCycle = halfCycles & 1;
            for (int i = 0; i < cycles; i++) TickDevices();
        }
        else
        {
            do
            {
                TickDevices();
                if (_fast && !_mos.InstructionBoundary) { _ = _mos.Tick(); }
                cycles++;
            }
            while (!_mos.InstructionBoundary && !_mos.Halted);
        }
        _runningZ80 = Bus.Z80Selected;
        // The 8502 first leaves reset after the Z80 has installed the RAM reset vector.
        if (!_runningZ80 && !_mosStarted)
        {
            _mos.Reset();
            _mosStarted = true;
        }
        return new(cycles, false);
    }

    // perf-reviewed 2026-12-18: Release 20k Z80 steps, best of five: 136.97 ms -> 145.35 ms, 360 B each.
    // The optional 1571 advances only when its ROM is supplied.
    private void TickDevices()
    {
        var result = _raster.Tick();
        _cia1.Tick(); _cia2.Tick();
        _host.SetIrqSource(C64InterruptSource.Vic, _vic.IrqAsserted);
        _z80.SetIrq(_cia1.IrqAsserted || _vic.IrqAsserted);
        _iec.AdvanceBus(1);
        for (int i = 0; i < _drives.Length; i++) _drives[i].AdvancePhysical();
        SerialPort.Advance(1);
        _cia2.PortAInput = (byte)(0x3F | (_iec.ClockReleased ? 0x40 : 0) | (_iec.DataReleased ? 0x80 : 0));
        _sid.Tick(); Vdc.Advance(1); Cassette.Advance(1);
        _capture.Observe(result);
        _frame = _capture.LatestFrame;
        _cycles++;
        if ((_cycles & 255) == 0) _keyboard.Advance(256);
    }

    public long CopyDisplay(Span<byte> pixels)
    {
        if (Display80) { Vdc.Render(pixels); return FrameVersion; }
        if (_frame is null) { pixels.Clear(); return FrameVersion; }
        var source = _frame.VisiblePixels.Span;
        for (int i = 0; i < Math.Min(source.Length, pixels.Length); i++) pixels[i] = (byte)(source[i].Index & 15);
        return FrameVersion;
    }

    public string ReadScreenText()
    {
        int columns = Display80 ? 80 : 40;
        int start = Display80 ? Vdc.ScreenAddress : _raster.MatrixBase;
        var text = new System.Text.StringBuilder();
        for (int row = 0; row < 25; row++)
        {
            for (int col = 0; col < columns; col++)
            {
                int address = start + row * (Display80 ? Vdc.ScreenRowStride : columns) + col;
                byte code = Display80 ? Vdc.ReadVideoRam(address) : Bus.ReadVic(_raster.Bank, (ushort)(address & 0x3FFF));
                int glyph = code & 0x7F;
                // Native screen codes use 1–26 for A–Z; CP/M also writes ASCII letters.
                text.Append(glyph < 32 ? (char)(glyph + 64) : glyph < 127 ? (char)glyph : ' ');
            }
            if (row < 24) text.AppendLine();
        }
        return text.ToString();
    }

    public byte ReadVic(byte bank, ushort offset) => Bus.ReadVic(bank, offset);
    public byte ReadRam(ushort address) => Bus.ReadPhysical(address);
    public byte ReadVicColorRam(ushort offset) => (byte)(_color[((Bus.ProcessorPins & 2) != 0 && !Bus.C64Mode ? 0x400 : 0) | (offset & 0x3FF)] & 15);

    public C128MachineState Capture() => new(1, Bus.Capture(), Vdc.Capture(), _mos.Capture(), _z80.Capture(),
        _cia1.CaptureState(), _cia2.CaptureState(), _raster.CaptureState(), _host.CaptureState(), _sid.CaptureState(),
        (byte[])_color.Clone(), _cycles, _runningZ80, _fast, Display80, _mosStarted,
        _keyboard.CaptureState(), _disk.CaptureState(), _iec.CaptureState(), (JoystickButtons[])_joysticks.Clone(), _cpuHost.NmiHigh,
        Cassette.CaptureState(), _extendedScan, (long[])_extendedKeyUntil.Clone(), _z80HalfCycle, PhysicalDrive?.Capture());

    public void Restore(C128MachineState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != 1 || state.Color.Length != _color.Length || state.Cycles < 0 || state.Z80HalfCycle is < 0 or > 1
            || state.Bus.Ram.Length != 0x20000 || state.Bus.Mmu.Length != 12
            || state.Vdc.Ram.Length != 0x4000 || state.Vdc.Registers.Length != 37
            || state.Mos.CpuName != _mos.Name || state.Z80.CpuName != _z80.Name
            || state.RunningZ80 != ((state.Bus.Mmu[5] & 1) == 0))
            throw new ArgumentException("Invalid C128 state.", nameof(state));
        _raster.ValidateState(state.Vic);
        _host.ValidateState(state.Host);
        _cia1.ValidateState(state.Cia1); _cia2.ValidateState(state.Cia2); _sid.ValidateState(state.Sid);
        if (state.Joysticks is not null && state.Joysticks.Length != _joysticks.Length)
            throw new ArgumentException("Invalid joystick state.", nameof(state));
        if (state.ExtendedKeyUntil is not null && (state.ExtendedKeyUntil.Length != 24 || Array.Exists(state.ExtendedKeyUntil, static value => value < 0)))
            throw new ArgumentException("Invalid extended keyboard state.", nameof(state));
        if (state.Disk is not null) _disk.ValidateState(state.Disk);
        if (state.Iec is not null) _iec.ValidateState(state.Iec);
        if (state.Cassette is not null) Cassette.ValidateState(state.Cassette);
        if ((state.PhysicalDrive is null) != (PhysicalDrive is null))
            throw new ArgumentException("C128 drive configuration differs from the saved state.", nameof(state));
        if (state.PhysicalDrive is not null) PhysicalDrive!.Validate(state.PhysicalDrive);
        Bus.Restore(state.Bus); Vdc.Restore(state.Vdc);
        _mos.Restore(state.Mos); _z80.Restore(state.Z80);
        _cia1.RestoreState(state.Cia1); _cia2.RestoreState(state.Cia2);
        _raster.RestoreState(state.Vic); _host.RestoreState(state.Host); _sid.RestoreState(state.Sid);
        state.Color.CopyTo(_color, 0);
        _cycles = state.Cycles; _runningZ80 = state.RunningZ80; _fast = state.Fast; Display80 = state.Display80;
        _mosStarted = state.MosStarted;
        _z80HalfCycle = state.Z80HalfCycle;
        if (state.Keyboard is not null) _keyboard.RestoreState(state.Keyboard);
        if (state.Disk is not null) _disk.RestoreState(state.Disk);
        if (state.Iec is not null) _iec.RestoreState(state.Iec);
        if (state.PhysicalDrive is not null) PhysicalDrive!.Restore(state.PhysicalDrive);
        if (state.Joysticks is not null) state.Joysticks.CopyTo(_joysticks, 0);
        _cpuHost.NmiHigh = state.NmiHigh ?? true;
        if (state.Cassette is not null) Cassette.RestoreState(state.Cassette);
        _extendedScan = state.ExtendedScan ?? 0xFF;
        if (state.ExtendedKeyUntil is not null) state.ExtendedKeyUntil.CopyTo(_extendedKeyUntil, 0); else Array.Clear(_extendedKeyUntil);
        _capture.Restart(); _frame = null;
    }

    public void Dispose()
    {
        UserPort.Dispose();
        for (int i = 0; i < _drives.Length; i++) _drives[i].Dispose();
        if (_iec.IsLineLevelMode) _iec.DisableLineLevelMode();
    }

    public void Sample(byte portAPins, byte portBPins, out byte portAInput, out byte portBInput)
    {
        portAInput = (byte)(_keyboard.ReadRows(portBPins) & ~(int)_joysticks[1]);
        portBInput = (byte)(_keyboard.ReadColumns(portAPins) & ~(int)_joysticks[0]);
        if (!Bus.C64Mode && (_extendedScan & 7) != 7)
        {
            for (int column = 0; column < 3; column++)
            {
                if ((_extendedScan & (1 << column)) != 0) continue;
                for (int row = 0; row < 8; row++)
                    if (_extendedKeyUntil[column * 8 + row] > _cycles) portBInput &= (byte)~(1 << row);
            }
        }
    }

    private byte ReadIo(ushort address) => address switch
    {
        >= 0xD000 and <= 0xD03F when !Bus.C64Mode && (address & 0x3F) == 0x2F => (byte)(_extendedScan | 0xF8),
        >= 0xD000 and <= 0xD03F when !Bus.C64Mode && (address & 0x3F) == 0x30 => (byte)(0xFE | (_fast ? 1 : 0)),
        >= 0xD000 and <= 0xD3FF => _vic.Read((ushort)(address & 0x3F)),
        >= 0xD400 and <= 0xD4FF => _sid.Read((uint)address),
        >= 0xD500 and <= 0xD7FF when Bus.C64Mode => _sid.Read((uint)address),
        >= 0xD600 and <= 0xD6FF when !Bus.C64Mode => (address & 1) == 0 ? Vdc.ReadStatus() : Vdc.ReadData(),
        >= 0xD800 and <= 0xDBFF => (byte)(0xF0 | _color[ColorAddress(address)]),
        // A held CPU read must not acknowledge the interrupt before the CPU resumes.
        >= 0xDC00 and <= 0xDCFF when (address & 15) == 13 && _cpuHost.StalledRead => 0,
        >= 0xDC00 and <= 0xDCFF => _cia1.Read((ushort)(address & 15)),
        >= 0xDD00 and <= 0xDDFF => _cia2.Read((ushort)(address & 15)),
        _ => 0xFF
    };

    private void WriteIo(ushort address, byte value)
    {
        switch (address)
        {
            case >= 0xD000 and <= 0xD3FF:
                if (!Bus.C64Mode && (address & 0x3F) == 0x30) _fast = (value & 1) != 0;
                else if (!Bus.C64Mode && (address & 0x3F) == 0x2F) _extendedScan = value;
                else _vic.Write((ushort)(address & 0x3F), value);
                break;
            case >= 0xD400 and <= 0xD4FF: _sid.Write((uint)address, value); break;
            case >= 0xD500 and <= 0xD7FF when Bus.C64Mode: _sid.Write((uint)address, value); break;
            case >= 0xD600 and <= 0xD6FF when !Bus.C64Mode:
                if ((address & 1) == 0) Vdc.Select(value); else Vdc.WriteData(value);
                break;
            case >= 0xD800 and <= 0xDBFF: _color[ColorAddress(address)] = (byte)(value & 15); break;
            case >= 0xDC00 and <= 0xDCFF: _cia1.Write((ushort)(address & 15), value); break;
            case >= 0xDD00 and <= 0xDDFF: _cia2.Write((ushort)(address & 15), value); break;
        }
    }

    private int ColorAddress(ushort address) => (address & 0x3FF) | (!Bus.C64Mode && (Bus.ProcessorPins & 1) != 0 ? 0x400 : 0);

    private sealed class Z80Bus(C128Bus bus) : IBus
    {
        public byte Read(uint address) => bus.ReadZ80((ushort)address);
        public void Write(uint address, byte value) => bus.WriteZ80((ushort)address, value);
    }

    private sealed class C128CpuHost(Cpu6502 cpu, Func<bool> enabled) : IC64HostCpu
    {
        private bool _nmiHigh = true;
        public bool StalledRead { get; private set; }
        public bool NmiHigh { get => _nmiHigh; set => _nmiHigh = value; }
        public ushort ProgramCounter => (ushort)cpu.ProgramCounter;
        public Mos6502BusTransfer? LastBusTransfer { get; private set; }
        public Mos6502TickResult Tick(bool rdyHigh, bool aecHigh)
        {
            if (!enabled()) { LastBusTransfer = null; return Mos6502TickResult.Advanced; }
            // VIC owns the bus while AEC is low. A stalled CPU must not read CIA's
            // interrupt register during those slots and clear its serial flag.
            if (!aecHigh)
            {
                cpu.ClockRdyStall();
                LastBusTransfer = null;
                return Mos6502TickResult.Advanced;
            }
            cpu.Rdy = rdyHigh;
            StalledRead = !rdyHigh;
            var cycle = cpu.Tick();
            StalledRead = false;
            LastBusTransfer = new((ushort)cycle.Address, cycle.IsWrite, cycle.Value, Mos6502TickResult.Advanced);
            return cpu.Halted ? Mos6502TickResult.Halted : Mos6502TickResult.Advanced;
        }
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void SetNmiPinHigh(bool high) { if (_nmiHigh && !high) cpu.RaiseHeldNmi(); _nmiHigh = high; }
    }
}

public sealed record C128MachineState(int Version, C128BusState Bus, C128VdcState Vdc, CpuSnapshot Mos, CpuSnapshot Z80,
    Cia6526State Cia1, Cia6526State Cia2, C64VicIIState Vic, C64CycleHostState Host, Mos6581SidState Sid,
    byte[] Color, long Cycles, bool RunningZ80, bool Fast, bool Display80, bool MosStarted = true,
    C64Keyboard.KeyboardState? Keyboard = null, C64DiskDrive.DriveState? Disk = null, CbmIecBus.BusState? Iec = null,
    JoystickButtons[]? Joysticks = null, bool? NmiHigh = null, CassetteDeckState? Cassette = null,
    byte? ExtendedScan = null, long[]? ExtendedKeyUntil = null, int Z80HalfCycle = 0,
    C128PhysicalDriveState? PhysicalDrive = null);
