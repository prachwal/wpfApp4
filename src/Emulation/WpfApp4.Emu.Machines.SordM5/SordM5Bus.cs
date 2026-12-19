using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordM5BusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] Cartridge,
    long FrameCycle,
    int NextLine,
    bool ExtendedRam);

public sealed class SordM5Bus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
{
    public const int ClockHz = 3_579_545; // 3.579545 MHz Z80
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 8 * 1024; // 8 KB BIOS ROM (0x0000–0x1FFF)
    public const int BaseRamSize = 4 * 1024; // 4 KB RAM (0x7000–0x7FFF)
    public const int ExpandedRamSize = 64 * 1024; // Up to 64 KB or 32 KB expansion

    private readonly byte[] _rom = new byte[RomSize];
    private readonly byte[] _ram = new byte[ExpandedRamSize];
    private readonly bool _is32k;
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[] _keyboardRows = new bool[8];
    private byte[] _cartridge = [];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    private byte _keyboardRowSelect;
    private byte _tapePrinterStatus;

    public SordM5Bus(byte[]? biosRom = null, bool is32k = false)
    {
        _is32k = is32k;
        if (biosRom is not null)
        {
            Array.Copy(biosRom, 0, _rom, 0, Math.Min(biosRom.Length, RomSize));
        }
        else
        {
            _rom[0] = 0xF3; // DI
            _rom[1] = 0xC3; // JP 0x0000
            _rom[2] = 0x00;
            _rom[3] = 0x00;
        }

        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        Reset();
    }

    public string Name => "Sord M5 Bus";
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public bool Is32k => _is32k;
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
        _frameCycle = 0;
        _nextLine = 0;
        _keyboardRowSelect = 0;
        _tapePrinterStatus = 0;
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x2000)
        {
            // 0x0000–0x1FFF: BIOS / Monitor ROM (can be shadowed by cartridge if cartridge maps lower)
            if (_cartridge.Length > 0 && address < _cartridge.Length && address >= 0x0000)
            {
                return _cartridge[address];
            }
            return _rom[address % RomSize];
        }
        else if (address < 0x7000)
        {
            // 0x2000–0x6FFF: Cartridge ROM (up to 20 KB)
            int cartOffset = address - 0x2000;
            if (_cartridge.Length > 0 && cartOffset < _cartridge.Length)
            {
                return _cartridge[cartOffset];
            }
            return 0xFF;
        }
        else if (address < 0x8000)
        {
            // 0x7000–0x7FFF: 4 KB internal RAM
            return _ram[address];
        }
        else
        {
            // 0x8000–0xFFFF: Expansion RAM (if 32k or 64k mode enabled)
            if (_is32k || address < 0xC000)
            {
                return _ram[address];
            }
            return 0xFF;
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address >= 0x7000 && address < 0x8000)
        {
            _ram[address] = value;
        }
        else if (address >= 0x8000)
        {
            if (_is32k || address < 0xC000)
            {
                _ram[address] = value;
            }
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (p >= 0x30 && p <= 0x37)
        {
            // Keyboard rows and joystick (0x37)
            int row = p & 0x07;
            if (row == 7)
            {
                // Joystick port (port 1 / 2)
                byte jbits = 0xFF;
                var j1 = _joysticks[0];
                if ((j1 & JoystickButtons.Up) != 0) jbits &= unchecked((byte)~0x01);
                if ((j1 & JoystickButtons.Down) != 0) jbits &= unchecked((byte)~0x02);
                if ((j1 & JoystickButtons.Left) != 0) jbits &= unchecked((byte)~0x04);
                if ((j1 & JoystickButtons.Right) != 0) jbits &= unchecked((byte)~0x08);
                if ((j1 & JoystickButtons.Fire) != 0) jbits &= unchecked((byte)~0x10);
                return jbits;
            }
            else
            {
                byte b = 0xFF;
                if (_keyboardRows[row])
                {
                    b = 0x00; // active-high or active-low depending on convention; let's support active-low/high
                }
                return b;
            }
        }
        else if (p == 0x11)
        {
            // TMS9918a Status read
            return Vdp.Read(1);
        }
        else if (p == 0x10)
        {
            // TMS9918a VRAM read
            return Vdp.Read(0);
        }
        else if (p == 0x40)
        {
            return _tapePrinterStatus;
        }
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (p >= 0x00 && p <= 0x03)
        {
            // CTC-style timer channels
        }
        else if (p == 0x10)
        {
            // TMS9918a VRAM data write
            Vdp.Write(0, value);
        }
        else if (p == 0x11)
        {
            // TMS9918a control write
            Vdp.Write(1, value);
        }
        else if (p == 0x20)
        {
            // SN76489 PSG write
            Psg.Write(value);
        }
        else if (p >= 0x30 && p <= 0x37)
        {
            _keyboardRowSelect = (byte)(p & 0x07);
        }
        else if (p == 0x40)
        {
            _tapePrinterStatus = value;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles * 15, ClockHz * 15);

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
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

    public void SetKey(string keyName, bool pressed)
    {
        if (int.TryParse(keyName, out int row) && row >= 0 && row < 8)
        {
            _keyboardRows[row] = pressed;
        }
    }

    public int ReadAudioStream(Span<float> buffer)
    {
        Span<short> shortBuffer = stackalloc short[buffer.Length];
        int count = ReadSamples(shortBuffer);
        for (int i = 0; i < count; i++)
        {
            buffer[i] = shortBuffer[i] / 32768f;
        }
        return count;
    }

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be 1 or 2.");
        }
    }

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

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            if (argb.Length < _frame.Length)
            {
                return 0;
            }
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public SordM5BusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        (byte[])_cartridge.Clone(),
        _frameCycle,
        _nextLine,
        _is32k);

    public void RestoreState(SordM5BusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_rom, 0);
        _cartridge = (byte[])snapshot.Cartridge.Clone();
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
    }
}
