using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxBusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] Cartridge,
    byte PageRegister,
    long FrameCycle,
    int NextLine,
    bool Is512);

public sealed class MtxBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
{
    public const int ClockHz = 4_000_000; // 4.0 MHz Z80
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 8 * 1024; // 8 KB OS ROM
    public const int PagedRomSize = 8 * 1024; // 8 KB Paged ROM
    public const int Ram500Size = 32 * 1024;
    public const int Ram512Size = 64 * 1024;

    private readonly byte[] _osRom = new byte[RomSize];
    private readonly byte[] _pagedRom = new byte[PagedRomSize * 2];
    private readonly byte[] _ram = new byte[Ram512Size];
    private readonly bool _is512;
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

    private byte _pageRegister; // Port 0x00: RELCPMH (bit 7) + ROM page (bits 4..6) + RAM page (bits 0..3)
    private byte _keyboardRowSelect;

    public MtxBus(byte[]? osRom = null, byte[]? pagedRom = null, bool is512 = true)
    {
        _is512 = is512;
        if (osRom is not null)
        {
            Array.Copy(osRom, 0, _osRom, 0, Math.Min(osRom.Length, RomSize));
        }
        else
        {
            _osRom[0] = 0xF3; // DI
            _osRom[1] = 0xC3; // JP 0x0000
            _osRom[2] = 0x00;
            _osRom[3] = 0x00;
        }

        Array.Fill(_pagedRom, (byte)0xFF);
        if (pagedRom is not null)
        {
            Array.Copy(pagedRom, 0, _pagedRom, 0, Math.Min(pagedRom.Length, _pagedRom.Length));
        }

        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        Reset();
    }

    public string Name => "Memotech MTX Bus";
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public bool Is512 => _is512;
    public byte PageRegister => _pageRegister;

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
        _pageRegister = 0;
        _keyboardRowSelect = 0;
        Vdp.RenderFramePreserveStatus(_indices);
        _cpu?.SetIrq(false);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        bool relcpmh = (_pageRegister & 0x80) != 0;

        if (!relcpmh && address < 0x2000)
        {
            // 0x0000–0x1FFF: 8 KB OS ROM
            return _osRom[address % RomSize];
        }
        else if (!relcpmh && address >= 0x2000 && address < 0x4000)
        {
            // 0x2000–0x3FFF: 8 KB Paged ROM (bits 4..6) / Cartridge
            int offset = address - 0x2000;
            int romPage = (_pageRegister >> 4) & 0x07;
            if (romPage == 0)
            {
                if (_cartridge.Length > 0 && offset < _cartridge.Length)
                {
                    return _cartridge[offset];
                }

                return _pagedRom[offset];
            }

            if (romPage == 1)
            {
                return _pagedRom[PagedRomSize + offset];
            }

            return 0xFF;
        }
        else
        {
            // 0xC000–0xFFFF: common 16 KB RAM; 0x4000–0xBFFF: paged 32 KB RAM bank (bits 0..3)
            int ramPage = _pageRegister & 0x0F;
            if (address >= 0xC000)
            {
                return _ram[address];
            }

            if (address >= 0x4000 && ramPage == 0)
            {
                int ramLimit = _is512 ? 65536 : 32768;
                return address < ramLimit ? _ram[address] : (byte)0xFF;
            }

            if (address < 0x4000 && relcpmh && ramPage == 0)
            {
                return _ram[address];
            }

            return 0xFF;
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        bool relcpmh = (_pageRegister & 0x80) != 0;
        int ramPage = _pageRegister & 0x0F;
        int ramLimit = _is512 ? 65536 : 32768;

        if (address >= 0xC000)
        {
            _ram[address] = value;
        }
        else if (address >= 0x4000 && ramPage == 0 && address < ramLimit)
        {
            _ram[address] = value;
        }
        else if (relcpmh && address < 0x4000 && ramPage == 0)
        {
            _ram[address] = value;
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (p == 0x01)
        {
            // VRAM data read
            return Vdp.Read(0);
        }
        else if (p == 0x02)
        {
            // VDP status read
            byte status = Vdp.Read(1);
            _cpu?.SetIrq(Vdp.IntPending);
            return status;
        }
        else if (p >= 0x05 && p <= 0x06)
        {
            // Keyboard matrix & joystick sense
            byte res = 0xFF;
            int row = _keyboardRowSelect & 0x07;
            if (row < 8 && _keyboardRows[row])
            {
                res = 0x00;
            }
            // Include joystick status if row matches or generic read
            var j1 = _joysticks[0];
            if ((j1 & JoystickButtons.Up) != 0) res &= unchecked((byte)~0x01);
            if ((j1 & JoystickButtons.Down) != 0) res &= unchecked((byte)~0x02);
            if ((j1 & JoystickButtons.Left) != 0) res &= unchecked((byte)~0x04);
            if ((j1 & JoystickButtons.Right) != 0) res &= unchecked((byte)~0x08);
            if ((j1 & JoystickButtons.Fire) != 0) res &= unchecked((byte)~0x10);
            return res;
        }
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (p == 0x00)
        {
            // Memory page / ROM enable register (RELCPMH + ROM page + RAM page)
            _pageRegister = value;
        }
        else if (p == 0x01)
        {
            // VRAM data write
            Vdp.Write(0, value);
        }
        else if (p == 0x02)
        {
            // VDP control write
            Vdp.Write(1, value);
            _cpu?.SetIrq(Vdp.IntPending);
        }
        else if (p == 0x05)
        {
            // Keyboard row drive
            _keyboardRowSelect = (byte)(value & 0x07);
        }
        else if (p == 0x06)
        {
            // SN76489 PSG sound write
            Psg.Write(value);
        }
        else if (p >= 0x08 && p <= 0x0B)
        {
            // CTC-style counter/timer channels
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

    public MtxBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_osRom.Clone(),
        (byte[])_cartridge.Clone(),
        _pageRegister,
        _frameCycle,
        _nextLine,
        _is512);

    public void RestoreState(MtxBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_osRom, 0);
        _cartridge = (byte[])snapshot.Cartridge.Clone();
        _pageRegister = snapshot.PageRegister;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
    }
}
