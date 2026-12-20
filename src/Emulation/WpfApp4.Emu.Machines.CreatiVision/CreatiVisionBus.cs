using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed record CreatiVisionBusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] Cartridge,
    long FrameCycle,
    int NextLine,
    bool VdpIntPending,
    Pia6820StateSnapshot? Pia = null,
    CreatiVisionTapeSnapshot? Tape = null,
    CassetteSignalState? TapeRecording = null);

public sealed class CreatiVisionBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IJoystickInput, IMatrixKeyboard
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
    private readonly MatrixKeyboardMap _keyboard = BuildKeyboardMap();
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
    public CassetteSignalRecorder TapeRecorder { get; } = new();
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
        TapeRecorder.Stop();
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
            for (int bank = 0; bank < 4; bank++)
                if ((_portAPins & (1 << bank)) == 0) input &= ReadKeyboard(bank);
            _pia.PortBInput = input;
        }

        return _pia.Read(reg);
    }

    private byte ReadKeyboard(int bank)
    {
        // MAME crvision.cpp read_keyboard scans the six raster rows and combines the modifier.
        int modifier = _keyboard.IsPressed(bank * 8 + 7, 7) ? 0 : 0x80;
        if ((bank & 1) == 0 && (_joysticks[bank / 2] & JoystickButtons.Fire) != 0) modifier = 0;
        int value = 0x7f;
        for (int row = 0; row < 6; row++)
        {
            value = 0x7f;
            for (int bit = 0; bit < 7; bit++)
                if (_keyboard.IsPressed(bank * 8 + row, bit)) value &= ~(1 << bit);
            if ((bank & 1) == 0)
            {
                var direction = _joysticks[bank / 2] & (JoystickButtons.Up | JoystickButtons.Down | JoystickButtons.Left | JoystickButtons.Right);
                (int r, int b) = direction switch
                {
                    JoystickButtons.Down => (1, 1),
                    JoystickButtons.Down | JoystickButtons.Right => (1, 0),
                    JoystickButtons.Right => (2, 2),
                    JoystickButtons.Up | JoystickButtons.Right => (2, 6),
                    JoystickButtons.Up => (3, 3),
                    JoystickButtons.Up | JoystickButtons.Left => (3, 4),
                    JoystickButtons.Left => (5, 5),
                    JoystickButtons.Down | JoystickButtons.Left => (5, 6),
                    _ => (-1, 0)
                };
                if (r == row) value &= ~(1 << b);
            }
            if (value < 0x7f)
            {
                if (value != 0x7f - (1 << row)) value -= 1 << row;
                break;
            }
        }
        return (byte)(value | modifier);
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) => _keyboard.SetPcKey(key, modifiers, pressed);
    public void SetKey(string keyName, bool pressed) => _keyboard.SetKeyByName(keyName, pressed);
    public void ReleaseAllKeys() => _keyboard.ReleaseAll();

    private static MatrixKeyboardMap BuildKeyboardMap() => new MatrixKeyboardMap(32, 8)
        // PA1 and PA3 are the two hand controllers' keyboard rasters.
        .Map(PcKey.F, 8, 1).Map(PcKey.G, 8, 2).Map(PcKey.Backspace, 8, 3)
        .Map(PcKey.A, 8, 4).Map(PcKey.S, 8, 5).Map(PcKey.D, 8, 6)
        .Map(PcKey.B, 9, 2).Map(PcKey.Z, 9, 3).Map(PcKey.X, 9, 4).Map(PcKey.C, 9, 5).Map(PcKey.V, 9, 6)
        .Map(PcKey.W, 10, 3).Map(PcKey.E, 10, 4).Map(PcKey.R, 10, 5).Map(PcKey.T, 10, 6)
        .Map(PcKey.Q, 11, 4).Map(PcKey.D4, 11, 5).Map(PcKey.D5, 11, 6)
        .Map(PcKey.D2, 12, 5).Map(PcKey.D6, 12, 6).Map(PcKey.D3, 13, 6)
        .Map(PcKey.LeftShift, 15, 7).Map(PcKey.RightShift, 15, 7)
        .Map(PcKey.U, 24, 1).Map(PcKey.Y, 24, 2).Map(PcKey.Enter, 24, 3)
        .Map(PcKey.P, 24, 4).Map(PcKey.O, 24, 5).Map(PcKey.I, 24, 6)
        .Map(PcKey.D7, 25, 2).Map(PcKey.OemOpenBrackets, 25, 3).Map(PcKey.D0, 25, 4)
        .Map(PcKey.D9, 25, 5).Map(PcKey.D8, 25, 6)
        .Map(PcKey.L, 26, 3).Map(PcKey.K, 26, 4).Map(PcKey.J, 26, 5).Map(PcKey.H, 26, 6)
        .Map(PcKey.OemCloseBrackets, 27, 4).Map(PcKey.OemComma, 27, 5).Map(PcKey.M, 27, 6)
        .Map(PcKey.OemQuestion, 28, 5).Map(PcKey.N, 28, 6).Map(PcKey.OemPeriod, 29, 6)
        .Map(PcKey.OemMinus, 31, 7).Map(PcKey.Space, 18, 3).Map(PcKey.D1, 2, 3)
        .Map(PcKey.LeftCtrl, 7, 7).Map(PcKey.RightCtrl, 7, 7);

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
        // MAME crvision.cpp uses PA6 for the motor and PA7 for cassette output.
        if (TapeRecorder.IsRecording)
            TapeRecorder.Advance(cycles, (_portAPins & 0x80) != 0, (_portAPins & 0x40) == 0);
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
        Tape?.Capture(),
        TapeRecorder.Capture());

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
        if (snapshot.TapeRecording is { } recording) TapeRecorder.Restore(recording);
    }
}
