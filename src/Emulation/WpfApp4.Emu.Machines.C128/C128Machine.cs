using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C128;

/// <summary>Commodore 128 with a shared bus, two processors, VIC-IIe, VDC, CIA and SID.</summary>
public sealed class C128Machine : IC64HostMemory, ICiaPortInputSource, IAudioStreamSource, IJoystickInput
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
    private readonly byte[] _color = new byte[0x800];
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly C128CpuHost _cpuHost;
    private readonly C64CycleHost _host;
    private readonly C64VicIIPalRasterScheduler _raster;
    private readonly C64VicIILiveFrameCapture _capture;
    private C64VicIIFrame? _frame;
    private long _cycles;
    private bool _runningZ80, _fast;

    public C128Machine(C128Roms roms)
    {
        Bus = new(roms);
        Vdc = new();
        _mos = new(Bus);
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
        _iec.Attach(_disk);
        Reset();
    }

    public C128Bus Bus { get; }
    public C128Vdc Vdc { get; }
    public C64Keyboard Keyboard => _keyboard;
    public C64DiskDrive Disk => _disk;
    public bool Display80 { get => Bus.ColumnKey80; set => Bus.ColumnKey80 = value; }
    public bool Z80Active => _runningZ80;
    public IDebuggableCpu ActiveCpu => _runningZ80 ? _z80 : _mos;
    public int SampleRate => _sid.SampleRate;
    public int ReadSamples(Span<short> destination) => _sid.ReadSamples(destination);
    public int JoystickPorts => 2;
    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        _joysticks[port - 1] = buttons;
    }
    public JoystickButtons GetJoystick(int port) => port is < 1 or > 2
        ? throw new ArgumentOutOfRangeException(nameof(port)) : _joysticks[port - 1];
    public (int Width, int Height) DisplaySize => Display80 ? (C128Vdc.Width, C128Vdc.Height) : (384, 272);
    public long FrameVersion => _cycles / 19656;

    public void Reset(bool clearRam = false)
    {
        Bus.Reset(clearRam);
        _runningZ80 = true;
        _fast = false;
        _cycles = 0;
        Array.Clear(_color);
        _cia1.Reset(); _cia2.Reset(); _vic.Reset(); _sid.Reset(); _keyboard.Reset(); _disk.Reset(); _iec.Reset();
        _mos.Reset(); _z80.Reset();
        _raster.Bank = 0;
        _capture.Restart();
        _frame = null;
        Vdc.Restore(new(new byte[37], new byte[0x4000], 0, 0));
    }

    /// <summary>Runs one instruction. CPU ownership changes only at an instruction boundary.</summary>
    public CpuStepResult Step()
    {
        if (!_runningZ80 && Bus.C64Mode && _mos.InstructionBoundary)
        {
            if ((_mos.ProgramCounter == _disk.Entry && _disk.TryLoad(_mos, Bus))
                || (_mos.ProgramCounter == _disk.SaveEntryAddress && _disk.TrySave(_mos, Bus)))
            {
                for (int i = 0; i < 6; i++) TickDevices();
                return new(6, false);
            }
        }
        int cycles = 0;
        if (_runningZ80)
        {
            var result = _z80.Step();
            cycles = Math.Max(1, (result.Cycles + 1) / 2);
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
        return new(cycles, false);
    }

    // perf-reviewed 2026-12-17: shared VIC capture publishes at frame boundaries; Release measured 136.41 ms and 360 bytes per 20k Z80 steps.
    private void TickDevices()
    {
        var result = _raster.Tick();
        _cia1.Tick(); _cia2.Tick();
        _host.SetIrqSource(C64InterruptSource.Vic, _vic.IrqAsserted);
        _z80.SetIrq(_cia1.IrqAsserted || _vic.IrqAsserted);
        _iec.AdvanceBus(1);
        _cia2.PortAInput = (byte)(0x3F | (_iec.ClockReleased ? 0x40 : 0) | (_iec.DataReleased ? 0x80 : 0));
        _sid.Tick(); Vdc.Advance(1);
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
                int address = start + row * columns + col;
                byte code = Display80 ? Vdc.ReadVideoRam(address) : Bus.ReadVic(_raster.Bank, (ushort)(address & 0x3FFF));
                int glyph = code & 0x7F;
                text.Append(glyph < 32 ? (char)(glyph + 64) : glyph < 64 ? (char)glyph : ' ');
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
        (byte[])_color.Clone(), _cycles, _runningZ80, _fast, Display80);

    public void Restore(C128MachineState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != 1 || state.Color.Length != _color.Length || state.Cycles < 0
            || state.Bus.Ram.Length != 0x20000 || state.Bus.Mmu.Length != 12
            || state.Vdc.Ram.Length != 0x4000 || state.Vdc.Registers.Length != 37
            || state.Mos.CpuName != _mos.Name || state.Z80.CpuName != _z80.Name
            || state.RunningZ80 != ((state.Bus.Mmu[5] & 1) == 0))
            throw new ArgumentException("Invalid C128 state.", nameof(state));
        _raster.ValidateState(state.Vic);
        _host.ValidateState(state.Host);
        _cia1.ValidateState(state.Cia1); _cia2.ValidateState(state.Cia2); _sid.ValidateState(state.Sid);
        Bus.Restore(state.Bus); Vdc.Restore(state.Vdc);
        _mos.Restore(state.Mos); _z80.Restore(state.Z80);
        _cia1.RestoreState(state.Cia1); _cia2.RestoreState(state.Cia2);
        _raster.RestoreState(state.Vic); _host.RestoreState(state.Host); _sid.RestoreState(state.Sid);
        state.Color.CopyTo(_color, 0);
        _cycles = state.Cycles; _runningZ80 = state.RunningZ80; _fast = state.Fast; Display80 = state.Display80;
        _capture.Restart(); _frame = null;
    }

    public void Sample(byte portAPins, byte portBPins, out byte portAInput, out byte portBInput)
    {
        portAInput = (byte)(_keyboard.ReadRows(portBPins) & ~(int)_joysticks[1]);
        portBInput = (byte)(_keyboard.ReadColumns(portAPins) & ~(int)_joysticks[0]);
    }

    private byte ReadIo(ushort address) => address switch
    {
        >= 0xD000 and <= 0xD03F when !Bus.C64Mode && (address & 0x3F) == 0x30 => (byte)(0xFE | (_fast ? 1 : 0)),
        >= 0xD000 and <= 0xD3FF => _vic.Read((ushort)(address & 0x3F)),
        >= 0xD400 and <= 0xD4FF => _sid.Read((uint)address),
        >= 0xD500 and <= 0xD7FF when Bus.C64Mode => _sid.Read((uint)address),
        >= 0xD600 and <= 0xD6FF when !Bus.C64Mode => (address & 1) == 0 ? Vdc.ReadStatus() : Vdc.ReadData(),
        >= 0xD800 and <= 0xDBFF => (byte)(0xF0 | _color[ColorAddress(address)]),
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
        public ushort ProgramCounter => (ushort)cpu.ProgramCounter;
        public Mos6502BusTransfer? LastBusTransfer { get; private set; }
        public Mos6502TickResult Tick(bool rdyHigh, bool aecHigh)
        {
            if (!enabled()) { LastBusTransfer = null; return Mos6502TickResult.Advanced; }
            cpu.Rdy = rdyHigh;
            var cycle = cpu.Tick();
            LastBusTransfer = new((ushort)cycle.Address, cycle.IsWrite, cycle.Value, Mos6502TickResult.Advanced);
            return cpu.Halted ? Mos6502TickResult.Halted : Mos6502TickResult.Advanced;
        }
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void SetNmiPinHigh(bool high) { if (_nmiHigh && !high) cpu.RaiseHeldNmi(); _nmiHigh = high; }
    }
}

public sealed record C128MachineState(int Version, C128BusState Bus, C128VdcState Vdc, CpuSnapshot Mos, CpuSnapshot Z80,
    Cia6526State Cia1, Cia6526State Cia2, C64VicIIState Vic, C64CycleHostState Host, Mos6581SidState Sid,
    byte[] Color, long Cycles, bool RunningZ80, bool Fast, bool Display80);
