using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Pia;

namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed record CreatiVisionBusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] Cartridge,
    long FrameCycle,
    int NextLine,
    bool VdpIntPending,
    Pia6820StateSnapshot? Pia = null,
    CreatiVisionTapeSnapshot? Tape = null);

public sealed class CreatiVisionBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IJoystickInput
{
    public const int ClockHz = 2_000_000; // 2.0 MHz 6502
    public const int CyclesPerLine = 128;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int BiosSize = 2 * 1024; // 2 KB BIOS ROM at F800 (mirrored at E000)
    public const int RamSize = 1 * 1024;  // 1 KB internal RAM (mirrored through 0FFF)
    public const int MaxCartridgeSize = 32 * 1024;

    private readonly byte[] _rom = new byte[BiosSize];
    private readonly byte[] _ram = new byte[RamSize];
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private byte[] _cartridge = [];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    private readonly Pia6820 _pia = new();
    private byte _piaDdra;
    private byte _portAPins = 0xff;

    public CreatiVisionBus(byte[]? biosRom = null)
    {
        if (biosRom is not null)
        {
            Array.Copy(biosRom, 0, _rom, 0, Math.Min(biosRom.Length, BiosSize));
        }
        else
        {
            _rom[0] = 0x4C; // JMP F800
            _rom[1] = 0x00;
            _rom[2] = 0xF8;
        }

        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        _pia.PortAOutput += output => _portAPins = (byte)(output | ~_piaDdra);
        Reset();
    }

    public string Name => "VTech CreatiVision Bus";
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public CreatiVisionTape? Tape { get; set; }
    public bool HasCartridge => _cartridge.Length > 0;

    public (int Width, int Height) FrameSize => (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Sn76489Psg.SampleRate;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
    }

    public void Reset()
    {
        Array.Clear(_ram);
        Vdp.Reset();
        Psg.Reset();
        _pia.Reset();
        _pia.SetCb1(true);
        _piaDdra = 0;
        _portAPins = 0xff;
        _frameCycle = 0;
        _nextLine = 0;
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x1000)
        {
            return _ram[address % RamSize];
        }
        else if (address < 0x2000)
        {
            return ReadPia((ushort)(address & 0x03));
        }
        else if (address < 0x3000)
        {
            ushort reg = (ushort)(address & 1);
            byte val = Vdp.Read(reg);
            if (reg == 1)
            {
                _cpu?.SetIrq(Vdp.IntPending);
            }
            return val;
        }
        else if (address < 0x4000)
        {
            return 0xFF;
        }
        else if (address < 0xC000)
        {
            if (_cartridge.Length > 0)
            {
                int offset = address - 0x4000;
                return _cartridge[offset % _cartridge.Length];
            }
            return 0xFF;
        }
        else
        {
            return _rom[address & (BiosSize - 1)];
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address < 0x1000)
        {
            _ram[address % RamSize] = value;
        }
        else if (address < 0x2000)
        {
            WritePia((ushort)(address & 0x03), value);
        }
        else if (address >= 0x3000 && address < 0x4000)
        {
            ushort reg = (ushort)(address & 1);
            Vdp.Write(reg, value);
            if (reg == 1)
            {
                _cpu?.SetIrq(Vdp.IntPending);
            }
        }
        else if (address >= 0xC000 && address < 0xE000)
        {
            Psg.Write(value);
        }
    }

    public byte In(ushort port) => 0xFF;
    public void Out(ushort port, byte value) { }

    // CreatiVision PIA register and pin wiring follows MAME's crvision.cpp.
    private byte ReadPia(ushort reg)
    {
        if (reg == 0)
        {
            _pia.PortAInput = (byte)(0x7f | ((_portAPins & 0x40) == 0 && Tape is { } tape ? tape.Input : 0x80));
        }
        else if (reg == 2)
        {
            byte input = 0xff;
            if ((_portAPins & 0x01) == 0) input &= ReadJoystick(_joysticks[0]);
            if ((_portAPins & 0x04) == 0) input &= ReadJoystick(_joysticks[1]);
            _pia.PortBInput = input;
        }

        return _pia.Read(reg);
    }

    private static byte ReadJoystick(JoystickButtons buttons)
    {
        // The PIA's active-low joystick raster encodes the direction in the selected row.
        int direction = (buttons & (JoystickButtons.Up | JoystickButtons.Down | JoystickButtons.Left | JoystickButtons.Right)) switch
        {
            JoystickButtons.Down => 0x02,
            JoystickButtons.Down | JoystickButtons.Right => 0x03,
            JoystickButtons.Right => 0x04,
            JoystickButtons.Up | JoystickButtons.Right => 0x44,
            JoystickButtons.Up => 0x08,
            JoystickButtons.Up | JoystickButtons.Left => 0x18,
            JoystickButtons.Left => 0x20,
            JoystickButtons.Down | JoystickButtons.Left => 0x60,
            _ => 0
        };
        return (byte)~(direction | ((buttons & JoystickButtons.Fire) != 0 ? 0x80 : 0));
    }

    private void WritePia(ushort reg, byte value)
    {
        if (reg == 0 && (_pia.Peek(1) & 4) == 0)
        {
            _piaDdra = value;
        }

        _pia.Write(reg, value);
        if (reg == 2 && (_pia.Peek(3) & 4) != 0)
        {
            Psg.Write(value);
            _pia.SetCb1(false);
            _pia.SetCb1(true);
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles * 15, ClockHz * 15);
        if (Tape is { } tape && (_portAPins & 0x40) == 0) tape.Advance(cycles);

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    _cpu?.SetIrq(Vdp.IntPending);
                    PublishFrame();
                }
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
        }
    }

    public void InsertCartridge(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        _cartridge = (byte[])romData.Clone();
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        _cartridge = [];
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        return _joysticks[port - 1];
    }

    private static void ValidatePort(int port)
    {
        if (port < 1 || port > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Joystick port must be 1 or 2.");
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    private void PublishFrame()
    {
        ReadOnlySpan<uint> palette = Tms9918a.Palette;
        lock (_frameLock)
        {
            for (int i = 0; i < _indices.Length; i++)
            {
                _frame[i] = palette[_indices[i]];
            }

            _frameVersion++;
        }
    }

    public CreatiVisionBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        (byte[])_cartridge.Clone(),
        _frameCycle,
        _nextLine,
        false,
        _pia.CaptureState(),
        Tape?.Capture());

    public void RestoreState(CreatiVisionBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Array.Copy(snapshot.Ram, _ram, Math.Min(snapshot.Ram.Length, _ram.Length));
        Array.Copy(snapshot.Rom, _rom, Math.Min(snapshot.Rom.Length, _rom.Length));
        _cartridge = (byte[])snapshot.Cartridge.Clone();
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        if (snapshot.Pia is { } pia)
        {
            _pia.RestoreState(pia);
            _piaDdra = pia.Ddra;
            _portAPins = (byte)(pia.Ora | ~pia.Ddra);
        }
        Tape = snapshot.Tape is { } tape ? CreatiVisionTape.Restore(tape) : null;
    }
}
