namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaRamseyAndGarySnapshot(
    byte GaryTimeout,
    byte GaryToEnb,
    byte GaryColdStart,
    byte GaryIdShift,
    byte RamseyControl);

/// <summary>
/// Amiga 3000 Fat Gary ($DE0000-$DE0002, $DE1002) and Ramsey ($DE0003, $DE0043) register model.
/// Matches the registers probed by Kickstart 3.1 A3000 (A3000 bonus + memory sizing at $07000000-$07FFFFFF).
/// </summary>
public sealed class AmigaRamseyAndGary
{
    public const uint StartAddress = 0xDE0000;
    public const uint EndAddress = 0xDE2000;
    public const byte GaryIdValue = 0x90;
    public const byte RamseyVersion04 = 0x0D;
    private const byte RamseyReadOnlyMask = 0x18; // bits 3 (RAMSIZE) and 4 (RAMWIDTH)
    private const byte RamseyWritableMask = unchecked((byte)~RamseyReadOnlyMask);

    private readonly byte _ramseyFixedBits;
    private byte _garyTimeout;
    private byte _garyToEnb;
    private byte _garyColdStart;
    private byte _garyIdShift;
    private byte _ramseyControl;

    public AmigaRamseyAndGary(int motherboardFastBytes)
    {
        _ramseyFixedBits = motherboardFastBytes > 4 * 1024 * 1024 ? (byte)0x08 : (byte)0x00;
        _ramseyControl = _ramseyFixedBits;
    }

    public byte RamseyControl => (byte)((_ramseyControl & RamseyWritableMask) | _ramseyFixedBits);

    public byte ReadByte(uint address)
    {
        uint offset = address & 0x1FFF;
        switch (offset)
        {
            case 0x0000: return _garyTimeout;
            case 0x0001: return _garyToEnb;
            case 0x0002: return _garyColdStart;
            case 0x0003: return RamseyControl;
            case 0x0043: return RamseyVersion04;
            case 0x1002:
                byte bit = (byte)(((GaryIdValue << _garyIdShift) & 0x80) != 0 ? 0x80 : 0x00);
                _garyIdShift = (byte)((_garyIdShift + 1) & 7);
                return bit;
            default:
                return 0xFF;
        }
    }

    public byte PeekByte(uint address)
    {
        uint offset = address & 0x1FFF;
        return offset switch
        {
            0x0000 => _garyTimeout,
            0x0001 => _garyToEnb,
            0x0002 => _garyColdStart,
            0x0003 => RamseyControl,
            0x0043 => RamseyVersion04,
            0x1002 => (byte)(((GaryIdValue << _garyIdShift) & 0x80) != 0 ? 0x80 : 0x00),
            _ => 0xFF
        };
    }

    public void WriteByte(uint address, byte value)
    {
        uint offset = address & 0x1FFF;
        switch (offset)
        {
            case 0x0000: _garyTimeout = (byte)(value & 0x80); break;
            case 0x0001: _garyToEnb = (byte)(value & 0x80); break;
            case 0x0002: _garyColdStart = (byte)(value & 0x80); break;
            case 0x0003: _ramseyControl = (byte)((value & RamseyWritableMask) | _ramseyFixedBits); break;
            case 0x1002: _garyIdShift = 0; break;
        }
    }

    public void HardReset()
    {
        _garyTimeout = 0;
        _garyToEnb = 0;
        _garyColdStart = 0;
        _garyIdShift = 0;
        _ramseyControl = _ramseyFixedBits;
    }

    public void SoftReset()
    {
        // Preserves GARY_COLDSTART ($DE0002) across CPU RESET instruction.
        _garyTimeout = 0;
        _garyToEnb = 0;
        _garyIdShift = 0;
    }

    public AmigaRamseyAndGarySnapshot Capture() =>
        new(_garyTimeout, _garyToEnb, _garyColdStart, _garyIdShift, _ramseyControl);

    public void Restore(AmigaRamseyAndGarySnapshot? snapshot)
    {
        if (snapshot is null) { HardReset(); return; }
        _garyTimeout = snapshot.GaryTimeout;
        _garyToEnb = snapshot.GaryToEnb;
        _garyColdStart = snapshot.GaryColdStart;
        _garyIdShift = snapshot.GaryIdShift;
        _ramseyControl = (byte)((snapshot.RamseyControl & RamseyWritableMask) | _ramseyFixedBits);
    }
}
