using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.MasterSystem;

public sealed record SmsBusSnapshot(
    string Profile,
    byte[] Ram,
    byte[] CartRam,
    byte RamControl,
    byte Bank0,
    byte Bank1,
    byte Bank2,
    byte MemControl,
    byte IoControl,
    long FrameCycle,
    int NextLine);

/// <summary>
/// Sega Master System / Game Gear system bus:
/// 8 KiB system RAM ($C000-$DFFF mirrored to $FFFF), Sega cartridge mapper ($FFFC-$FFFF)
/// with 16 KiB ROM banks and 32 KiB banked cartridge RAM, Mode 4 VDP ($BE/$BF, V/H counters $7E/$7F),
/// SN76489 PSG ($40-$7F write), and controller ports ($DC/$DD + Game Gear $00).
/// </summary>
public sealed class SmsBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IJoystickInput
{
    public const string SmsProfile = "sms";
    public const string GgProfile = "gg";
    public const int ClockHz = 3_579_545;
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RamSize = 8 * 1024;
    public const int CartRamSize = 32 * 1024;

    private readonly string _profile;
    private readonly byte[] _ram = new byte[RamSize];
    private readonly byte[] _cartRam = new byte[CartRamSize];
    private readonly uint[] _frame;
    private readonly Lock _frameLock = new();
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[] _fire2 = new bool[2];

    private byte[] _cartridge = [];
    private int _bankCount;
    private IInterruptible? _cpu;
    private byte _ramControl;
    private byte _bank0;
    private byte _bank1 = 1;
    private byte _bank2 = 2;
    private byte _memControl;
    private byte _ioControl = 0xFF;
    private bool _pauseOrStartPressed;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    public SmsBus(string profile = SmsProfile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string normalized = profile.ToLowerInvariant();
        if (normalized is not (SmsProfile or GgProfile))
        {
            throw new ArgumentException($"Unsupported Master System profile '{profile}'. Expected '{SmsProfile}' or '{GgProfile}'.", nameof(profile));
        }

        _profile = normalized;
        IsGameGear = _profile == GgProfile;
        Vdp = new SmsVdp(IsGameGear);
        Psg = new Sn76489Psg();
        _frame = new uint[Vdp.FrameSize];
        Reset();
    }

    public string Name => IsGameGear ? "Sega Game Gear bus" : "Sega Master System bus";
    public string Profile => _profile;
    public bool IsGameGear { get; }
    public SmsVdp Vdp { get; }
    public Sn76489Psg Psg { get; }
    public bool HasCartridge => _cartridge.Length > 0;
    public ReadOnlyMemory<byte> Cartridge => _cartridge;

    public (int Width, int Height) FrameSize => (Vdp.FrameWidth, Vdp.FrameHeight);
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
        _ramControl = 0;
        _bank0 = 0;
        _bank1 = 1;
        _bank2 = 2;
        _memControl = 0;
        _ioControl = 0xFF;
        _frameCycle = 0;
        _nextLine = 0;
        Vdp.Reset();
        Psg.Reset();
        _cpu?.SetIrq(false);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x0400)
        {
            return ReadRomBank(0, address);
        }

        if (address < 0x4000)
        {
            return ReadRomBank(_bank0, address & 0x3FFF);
        }

        if (address < 0x8000)
        {
            return ReadRomBank(_bank1, address & 0x3FFF);
        }

        if (address < 0xC000)
        {
            if ((_ramControl & 0x08) != 0)
            {
                int cartRamBank = (_ramControl & 0x04) != 0 ? 1 : 0;
                return _cartRam[(cartRamBank << 14) | (address & 0x3FFF)];
            }

            return ReadRomBank(_bank2, address & 0x3FFF);
        }

        return _ram[address & 0x1FFF];
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address is >= 0x8000 and < 0xC000)
        {
            if ((_ramControl & 0x08) != 0)
            {
                int cartRamBank = (_ramControl & 0x04) != 0 ? 1 : 0;
                _cartRam[(cartRamBank << 14) | (address & 0x3FFF)] = value;
            }

            return;
        }

        if (address < 0xC000)
        {
            return;
        }

        _ram[address & 0x1FFF] = value;

        switch (address)
        {
            case 0xFFFC:
                _ramControl = value;
                break;
            case 0xFFFD:
                _bank0 = value;
                break;
            case 0xFFFE:
                _bank1 = value;
                break;
            case 0xFFFF:
                _bank2 = value;
                break;
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);

        if (IsGameGear && p <= 0x06)
        {
            return p switch
            {
                0x00 => (byte)(0x40 | (_pauseOrStartPressed ? 0x00 : 0x80)),
                0x01 => 0x7F,
                0x02 => 0xFF,
                0x03 => 0x00,
                0x04 => 0xFF,
                0x05 => 0x00,
                _ => 0xFF
            };
        }

        return (p & 0xC0) switch
        {
            0x40 => (p & 1) == 0
                ? SmsVdp.ReadVCounter(_nextLine)
                : SmsVdp.ReadHCounter(_frameCycle, CyclesPerLine),
            0x80 => ReadVdp(p),
            0xC0 => (p & 1) == 0 ? ReadPortDc() : ReadPortDd(),
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);

        if (IsGameGear && p <= 0x06)
        {
            return;
        }

        switch (p & 0xC0)
        {
            case 0x00:
                if ((p & 1) == 0)
                {
                    _memControl = value;
                }
                else
                {
                    _ioControl = value;
                }
                break;
            case 0x40:
                Psg.Write(value);
                break;
            case 0x80:
                Vdp.Write(p, value);
                SyncVdpIrq();
                break;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        // SN76489Psg divides masterTicks by 15 internally, so scale Z80 cycles by 15 for exact 1:1 3.579545 MHz clocking.
        Psg.Advance(cycles * 15, ClockHz * 15);

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < LinesPerFrame && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.StepLine(_nextLine);
                if (_nextLine == SmsVdp.SmsHeight)
                {
                    PublishFrame();
                }

                _nextLine++;
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
        }

        SyncVdpIrq();
    }

    public void LoadCartridge(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        if (romData.Length == 0)
        {
            throw new ArgumentException("Cartridge ROM must not be empty.", nameof(romData));
        }

        int offset = romData.Length > 512 && (romData.Length % 16384) == 512 ? 512 : 0;
        int length = romData.Length - offset;
        if (length <= 0)
        {
            throw new ArgumentException("Cartridge ROM must not be empty.", nameof(romData));
        }

        _cartridge = romData.AsSpan(offset, length).ToArray();
        _bankCount = Math.Max(1, _cartridge.Length / 0x4000);
        Array.Clear(_cartRam);
    }

    public void InsertCartridge(byte[] romData)
    {
        LoadCartridge(romData);
        _ = Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        _cartridge = [];
        _bankCount = 0;
        Array.Clear(_cartRam);
        _ = Interlocked.Exchange(ref _resetRequested, 1);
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

    public void SetFire2(int port, bool pressed)
    {
        ValidatePort(port);
        _fire2[port - 1] = pressed;
    }

    public void SetPauseOrStart(bool pressed)
    {
        if (!IsGameGear && pressed && !_pauseOrStartPressed)
        {
            _cpu?.RaiseNmi();
        }

        _pauseOrStartPressed = pressed;
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _frame.Length)
        {
            throw new ArgumentException($"Frame buffer must be {Vdp.FrameWidth}x{Vdp.FrameHeight} pixels.", nameof(argb));
        }

        lock (_frameLock)
        {
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    public SmsBusSnapshot CaptureState() =>
        new(
            _profile,
            (byte[])_ram.Clone(),
            (byte[])_cartRam.Clone(),
            _ramControl,
            _bank0,
            _bank1,
            _bank2,
            _memControl,
            _ioControl,
            _frameCycle,
            _nextLine);

    public void RestoreState(SmsBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.Profile, _profile, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Bus profile mismatch in snapshot.", nameof(snapshot));
        }

        if (snapshot.Ram is null || snapshot.Ram.Length != RamSize)
        {
            throw new ArgumentException($"SMS bus snapshot must contain {RamSize} bytes of RAM.", nameof(snapshot));
        }

        if (snapshot.CartRam is null || snapshot.CartRam.Length != CartRamSize)
        {
            throw new ArgumentException($"SMS bus snapshot must contain {CartRamSize} bytes of cartridge RAM.", nameof(snapshot));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.FrameCycle);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.NextLine);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.NextLine, LinesPerFrame);

        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.CartRam.CopyTo(_cartRam, 0);
        _ramControl = snapshot.RamControl;
        _bank0 = snapshot.Bank0;
        _bank1 = snapshot.Bank1;
        _bank2 = snapshot.Bank2;
        _memControl = snapshot.MemControl;
        _ioControl = snapshot.IoControl;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _ = Interlocked.Exchange(ref _resetRequested, 0);
        PublishFrame();
        SyncVdpIrq();
    }

    private byte ReadRomBank(int bank, int offset)
    {
        if (_cartridge.Length == 0)
        {
            return 0xFF;
        }

        if (_cartridge.Length < 0x4000)
        {
            return _cartridge[offset % _cartridge.Length];
        }

        int resolvedBank = bank % _bankCount;
        int index = resolvedBank * 0x4000 + offset;
        return index < _cartridge.Length ? _cartridge[index] : _cartridge[index % _cartridge.Length];
    }

    private byte ReadVdp(byte port)
    {
        byte value = Vdp.Read(port);
        SyncVdpIrq();
        return value;
    }

    private byte ReadPortDc()
    {
        JoystickButtons p1 = _joysticks[0];
        JoystickButtons p2 = _joysticks[1];
        byte result = 0xFF;
        if ((p1 & JoystickButtons.Up) != 0) result = (byte)(result & ~0x01);
        if ((p1 & JoystickButtons.Down) != 0) result = (byte)(result & ~0x02);
        if ((p1 & JoystickButtons.Left) != 0) result = (byte)(result & ~0x04);
        if ((p1 & JoystickButtons.Right) != 0) result = (byte)(result & ~0x08);
        if ((p1 & JoystickButtons.Fire) != 0) result = (byte)(result & ~0x10);
        if (_fire2[0]) result = (byte)(result & ~0x20);
        if ((p2 & JoystickButtons.Up) != 0) result = (byte)(result & ~0x40);
        if ((p2 & JoystickButtons.Down) != 0) result = (byte)(result & ~0x80);
        return result;
    }

    private byte ReadPortDd()
    {
        JoystickButtons p2 = _joysticks[1];
        byte result = 0xFF;
        if ((p2 & JoystickButtons.Left) != 0) result = (byte)(result & ~0x01);
        if ((p2 & JoystickButtons.Right) != 0) result = (byte)(result & ~0x02);
        if ((p2 & JoystickButtons.Fire) != 0) result = (byte)(result & ~0x04);
        if (_fire2[1]) result = (byte)(result & ~0x08);
        return result;
    }

    private void SyncVdpIrq() => _cpu?.SetIrq(Vdp.IntPending);

    private void PublishFrame()
    {
        lock (_frameLock)
        {
            Vdp.CopyVisibleFrame(_frame);
            _frameVersion++;
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Master System supports controller ports 1 and 2.");
        }
    }
}
