namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Videx Videoterm / AE Viewmaster 80 compatible 80-column card for slot 3.</summary>
public sealed class Apple2EightyColumnCard : IApple2ExpansionCard
{
    public const int Slot = 3;
    public const int VramLength = 2 * 1024;
    public const int RomLength = 2 * 1024;
    public const int Columns = 80;
    public const int Rows = 24;
    private readonly byte[] _vram = new byte[VramLength];
    private readonly byte[] _crtc = new byte[18];
    private readonly byte[]? _rom;
    private int _crtcRegister;
    private int _bank;
    private bool _displayActive;

    public Apple2EightyColumnCard(byte[]? rom = null)
    {
        if (rom is not null && rom.Length != RomLength)
            throw new ArgumentException("80-column card firmware must be 2 KiB.", nameof(rom));
        _rom = rom?.ToArray();
        Array.Fill(_vram, (byte)0xA0);
    }

    public string Name => "Videx 80-Column Card (slot 3)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;
    public bool IsDisplayActive => _displayActive;
    public int Bank => _bank;
    public int StartAddress => ((_crtc[12] << 8) | _crtc[13]) & 0x07FF;
    public int CursorAddress => ((_crtc[14] << 8) | _crtc[15]) & 0x07FF;

    public void SetDisplayActive(bool active) => _displayActive = active;

    public byte ReadVram(int offset) => _vram[offset & (VramLength - 1)];

    public void WriteVram(int offset, byte value) => _vram[offset & (VramLength - 1)] = value;

    public byte ReadIo(uint offset)
    {
        offset &= 0x0F;
        _bank = (int)((offset >> 2) & 3);
        if ((offset & 1) != 0 && (uint)_crtcRegister < (uint)_crtc.Length)
            return _crtc[_crtcRegister];
        return 0xFF;
    }

    public void WriteIo(uint offset, byte value)
    {
        offset &= 0x0F;
        _bank = (int)((offset >> 2) & 3);
        if ((offset & 1) == 0)
            _crtcRegister = value & 0x1F;
        else if ((uint)_crtcRegister < (uint)_crtc.Length)
            _crtc[_crtcRegister] = value;
    }

    public byte ReadRom(uint offset)
    {
        if (_rom is null) return 0xFF;
        _displayActive = true;
        return _rom[0x700 + (offset & 0xFF)];
    }

    public byte ReadExpansionRom(uint offset)
    {
        if (_rom is null) return 0xFF;
        offset &= 0x7FF;
        if (offset is >= 0x400 and < 0x600)
            return _vram[(_bank << 9) | (int)(offset & 0x1FF)];
        return _rom[offset];
    }

    public void WriteExpansion(uint offset, byte value)
    {
        offset &= 0x7FF;
        if (offset is >= 0x400 and < 0x600)
            _vram[(_bank << 9) | (int)(offset & 0x1FF)] = value;
    }

    public void Reset()
    {
        _crtcRegister = 0;
        _bank = 0;
        _displayActive = false;
        Array.Clear(_crtc);
        Array.Fill(_vram, (byte)0xA0);
    }

    public void Advance(long cycles) { }
}
