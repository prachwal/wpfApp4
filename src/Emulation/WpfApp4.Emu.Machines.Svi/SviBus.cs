using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Machines.Svi;

public sealed record SviBusSnapshot(
    byte[] Ram,
    byte[] RomBank,
    int SelectedRomBank,
    long FrameCycle,
    int NextLine,
    bool VdpIntPending);

public sealed class SviBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
{
    public const int ClockHz = 3_579_545;
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 32 * 1024;
    public const int RamSize318 = 32 * 1024;
    public const int RamSize328 = 64 * 1024;

    private readonly byte[] _rom = new byte[RomSize];
    private readonly byte[] _ram = new byte[RamSize328];
    private readonly bool _isSvi318;
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();
    
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[] _keyboardRows = new bool[12];
    private readonly PcmRing _pcm = new();
    private byte _keyRowSelect;
    private byte[] _cartridge = [];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;
    private int _selectedRomBank;

    public SviBus(byte[]? biosRom = null, bool isSvi318 = false)
    {
        _isSvi318 = isSvi318;
        if (biosRom is not null)
        {
            Array.Copy(biosRom, 0, _rom, 0, Math.Min(biosRom.Length, RomSize));
        }
        else
        {
            _rom[0] = 0xF3;
            _rom[1] = 0x18;
            _rom[2] = 0xFE;
        }

        Vdp = new Tms9918a();
        Psg = new Ay38910(ClockHz);
        Psg.AttachOutput(_pcm);
        Reset();
    }

    public string Name => "Spectravideo SVI Bus";
    public Tms9918a Vdp { get; }
    public Ay38910 Psg { get; }
    public bool IsSvi318 => _isSvi318;
    public bool HasCartridge => _cartridge.Length > 0;

    public (int Width, int Height) FrameSize => (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Ay38910.SampleRateHz;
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
        _selectedRomBank = 0;
        Vdp.RenderFramePreserveStatus(_indices);
        _cpu?.SetIrq(false);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x8000)
        {
            if (_cartridge.Length > 0 && address >= 0x4000)
            {
                return _cartridge[(address - 0x4000) % _cartridge.Length];
            }
            return _rom[address % RomSize];
        }
        else
        {
            int ramAddr = address - 0x8000;
            if (_isSvi318 && ramAddr >= RamSize318)
            {
                return 0xFF;
            }
            return _ram[ramAddr % _ram.Length];
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address >= 0x8000)
        {
            int ramAddr = address - 0x8000;
            if (!_isSvi318 || ramAddr < RamSize318)
            {
                _ram[ramAddr % _ram.Length] = value;
            }
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        return p switch
        {
            0x84 => Vdp.Read((ushort)(p & 1)),
            0x85 => ReadVdpStatus(),
            0x90 => Psg.In(0),
            0x98 => ReadPpiPortA(),
            0x99 => ReadPpiPortB(),
            0x9A => 0xFF,
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        switch (p)
        {
            case 0x80 or 0x81:
                Vdp.Write((ushort)(p & 1), value);
                _cpu?.SetIrq(Vdp.IntPending);
                break;
            case 0x88:
                Psg.Out(0, value);
                break;
            case 0x8C:
                Psg.Out(1, value);
                break;
            case 0x9B:
                _keyRowSelect = (byte)(value & 0x0F);
                break;
        }
    }

    private byte ReadPpiPortA()
    {
        int b = 0xFF;
        var j1 = _joysticks[0];
        if ((j1 & JoystickButtons.Up) != 0) b &= ~1;
        if ((j1 & JoystickButtons.Down) != 0) b &= ~2;
        if ((j1 & JoystickButtons.Left) != 0) b &= ~4;
        if ((j1 & JoystickButtons.Right) != 0) b &= ~8;
        if ((j1 & JoystickButtons.Fire) != 0) b &= ~16;

        var j2 = _joysticks[1];
        if ((j2 & JoystickButtons.Up) != 0) b &= ~32;
        if ((j2 & JoystickButtons.Down) != 0) b &= ~64;
        if ((j2 & JoystickButtons.Left) != 0) b &= ~128;
        return (byte)b;
    }

    private byte ReadPpiPortB()
    {
        byte b = 0xFF;
        int row = _keyRowSelect & 0x0F;
        if (row < 12 && _keyboardRows[row])
        {
            b = 0x00;
        }
        return b;
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles);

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

    private byte ReadVdpStatus()
    {
        byte status = Vdp.Read(1);
        _cpu?.SetIrq(Vdp.IntPending);
        return status;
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
        int row = keyName.ToUpperInvariant() switch
        {
            "D0" or "0" => 0,
            "D1" or "1" => 1,
            "D2" or "2" => 2,
            "D3" or "3" => 3,
            "D4" or "4" => 4,
            "D5" or "5" => 5,
            "D6" or "6" => 6,
            "D7" or "7" => 7,
            "D8" or "8" => 8,
            "D9" or "9" => 9,
            _ => -1
        };
        if (row >= 0 && row < 12)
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

    public int ReadSamples(Span<short> destination) => _pcm.Read(destination);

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

    public SviBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        _selectedRomBank,
        _frameCycle,
        _nextLine,
        false);

    public void RestoreState(SviBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.RomBank.CopyTo(_rom, 0);
        _selectedRomBank = snapshot.SelectedRomBank;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
    }
}
