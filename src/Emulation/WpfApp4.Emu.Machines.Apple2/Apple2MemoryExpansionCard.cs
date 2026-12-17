namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Apple II Memory Expansion ("Slinky") 1 MiB RAM card for slot 4.</summary>
public sealed class Apple2MemoryExpansionCard : IApple2ExpansionCard
{
    public const int Slot = 4;
    public const int MemorySize = 1024 * 1024;
    public const int RomLength = 4 * 1024;
    private readonly byte[] _ram = new byte[MemorySize];
    private readonly byte[]? _rom;
    private uint _address;

    public Apple2MemoryExpansionCard(byte[]? rom = null)
    {
        if (rom is not null && rom.Length is not (RomLength or 2 * 1024))
            throw new ArgumentException("Memory Expansion firmware must be 2 KiB or 4 KiB.", nameof(rom));
        _rom = rom?.ToArray();
    }

    public string Name => "Apple II Memory Expansion Card (1 MiB, slot 4)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;
    public uint Address => _address;

    public byte ReadIo(uint offset)
    {
        switch (offset & 0x0F)
        {
            case 0: return (byte)(_address & 0xFF);
            case 1: return (byte)((_address >> 8) & 0xFF);
            case 2: return (byte)((_address >> 16) & 0xFF);
            case 3:
                byte value = _address < MemorySize ? _ram[_address] : (byte)0xFF;
                _address = (_address + 1) & 0x00FFFFFF;
                return value;
            default:
                return 0xFF;
        }
    }

    public void WriteIo(uint offset, byte value)
    {
        switch (offset & 0x0F)
        {
            case 0: _address = (_address & 0xFFFF00) | value; break;
            case 1: _address = (_address & 0xFF00FF) | ((uint)value << 8); break;
            case 2: _address = (_address & 0x00FFFF) | ((uint)value << 16); break;
            case 3:
                if (_address < MemorySize) _ram[_address] = value;
                _address = (_address + 1) & 0x00FFFFFF;
                break;
        }
    }

    public byte ReadRom(uint offset) => _rom is null
        ? (byte)0xFF
        : _rom.Length == RomLength ? _rom[0x700 + (offset & 0xFF)] : _rom[offset & 0xFF];

    public byte ReadExpansionRom(uint offset) => _rom is null
        ? (byte)0xFF
        : _rom.Length == RomLength ? _rom[0x800 + (offset & 0x7FF)] : _rom[offset & 0x7FF];

    public void WriteExpansion(uint offset, byte value) { }

    public void Reset() => _address = 0;

    public void Advance(long cycles) { }
}
