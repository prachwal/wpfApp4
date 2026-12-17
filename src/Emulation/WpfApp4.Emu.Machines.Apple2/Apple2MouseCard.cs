namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>AppleMouse II interface card for slot 2 (supports optional 2 KiB ROM and host pointer updates).</summary>
public sealed class Apple2MouseCard : IApple2InterruptCard
{
    public const int Slot = 2;
    public const int RomLength = 2 * 1024;
    private const int DefaultMaxX = 1023;
    private const int DefaultMaxY = 1023;

    private readonly byte[]? _rom;
    private int _x;
    private int _y;
    private int _minX;
    private int _maxX = DefaultMaxX;
    private int _minY;
    private int _maxY = DefaultMaxY;
    private bool _buttonDown;
    private bool _previousButtonDown;
    private bool _movedSinceRead;
    private byte _mode;
    private byte _status;
    private bool _irqPending;
    private long _vblCounter;
    private int _lastRegisterIndex;

    public Apple2MouseCard(byte[]? rom = null)
    {
        if (rom is not null && rom.Length != RomLength)
            throw new ArgumentException("AppleMouse II firmware must be 2 KiB.", nameof(rom));
        _rom = rom?.ToArray();
    }

    public string Name => "AppleMouse II (slot 2)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;
    public bool InterruptPending => _irqPending;
    public int X => _x;
    public int Y => _y;
    public bool ButtonDown => _buttonDown;
    public byte Mode => _mode;
    public byte Status => _status;

    public void SetPosition(int x, int y, bool buttonDown)
    {
        int clampedX = Math.Clamp(x, _minX, _maxX);
        int clampedY = Math.Clamp(y, _minY, _maxY);
        if (clampedX != _x || clampedY != _y)
        {
            _x = clampedX;
            _y = clampedY;
            _movedSinceRead = true;
            if ((_mode & 0x01) != 0 && (_mode & 0x02) != 0)
            {
                _status |= 0x02;
                _irqPending = true;
            }
        }

        if (buttonDown != _buttonDown)
        {
            _previousButtonDown = _buttonDown;
            _buttonDown = buttonDown;
            if (buttonDown && (_mode & 0x01) != 0 && (_mode & 0x04) != 0)
            {
                _status |= 0x04;
                _irqPending = true;
            }
        }
    }

    public void SetClamp(int minX, int maxX, int minY, int maxY)
    {
        _minX = Math.Min(minX, maxX);
        _maxX = Math.Max(minX, maxX);
        _minY = Math.Min(minY, maxY);
        _maxY = Math.Max(minY, maxY);
        _x = Math.Clamp(_x, _minX, _maxX);
        _y = Math.Clamp(_y, _minY, _maxY);
    }

    public byte ReadIo(uint offset)
    {
        switch (offset & 0x0F)
        {
            case 0x00: return (byte)(_x & 0xFF);
            case 0x01: return (byte)((_x >> 8) & 0xFF);
            case 0x02: return (byte)(_y & 0xFF);
            case 0x03: return (byte)((_y >> 8) & 0xFF);
            case 0x04: return ComputeStatusByte();
            case 0x05: return _mode;
            case 0x06:
                _irqPending = false;
                _status &= 0xF1;
                return ComputeStatusByte();
            default:
                return (byte)_lastRegisterIndex;
        }
    }

    public void WriteIo(uint offset, byte value)
    {
        _lastRegisterIndex = (int)(offset & 0x0F);
        switch (_lastRegisterIndex)
        {
            case 0x00: _x = Math.Clamp((_x & 0xFF00) | value, _minX, _maxX); break;
            case 0x01: _x = Math.Clamp((_x & 0x00FF) | (value << 8), _minX, _maxX); break;
            case 0x02: _y = Math.Clamp((_y & 0xFF00) | value, _minY, _maxY); break;
            case 0x03: _y = Math.Clamp((_y & 0x00FF) | (value << 8), _minY, _maxY); break;
            case 0x05: _mode = (byte)(value & 0x0F); break;
            case 0x06:
                _x = Math.Clamp(0, _minX, _maxX);
                _y = Math.Clamp(0, _minY, _maxY);
                _movedSinceRead = false;
                _irqPending = false;
                _status = 0;
                break;
        }
    }

    public byte ReadRom(uint offset) => _rom is null ? (byte)0xFF : _rom[offset & 0xFF];
    public byte ReadExpansionRom(uint offset) => _rom is null ? (byte)0xFF : _rom[offset & 0x07FF];
    public void WriteExpansion(uint offset, byte value) { }

    public void Reset()
    {
        _x = 0;
        _y = 0;
        _minX = 0;
        _maxX = DefaultMaxX;
        _minY = 0;
        _maxY = DefaultMaxY;
        _buttonDown = false;
        _previousButtonDown = false;
        _movedSinceRead = false;
        _mode = 0;
        _status = 0;
        _irqPending = false;
        _vblCounter = 0;
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0 || (_mode & 0x01) == 0 || (_mode & 0x08) == 0) return;
        const long cyclesPerFrame = Apple2Machine.ClockHz / 60;
        _vblCounter += cycles;
        if (_vblCounter >= cyclesPerFrame)
        {
            _vblCounter %= cyclesPerFrame;
            _status |= 0x08;
            _irqPending = true;
        }
    }

    private byte ComputeStatusByte()
    {
        byte status = (byte)(_status & 0x0E);
        if (_movedSinceRead) status |= 0x20;
        if (_previousButtonDown) status |= 0x40;
        if (_buttonDown) status |= 0x80;
        _movedSinceRead = false;
        _previousButtonDown = _buttonDown;
        return status;
    }
}
