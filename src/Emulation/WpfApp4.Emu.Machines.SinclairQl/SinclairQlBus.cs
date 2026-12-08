using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>20-bit QL address map. This bus intentionally does not advertise direct 16-bit RAM access.</summary>
public sealed class SinclairQlBus : IM68kBus
{
    public const uint AddressMask = 0x000F_FFFF;
    public const uint RomStart = 0x00000;
    public const int RomLength = 48 * 1024;
    public const uint IoStart = 0x18000;
    public const uint Screen0Start = Zx8301Video.BaseScreen0;
    public const uint Screen1Start = Zx8301Video.BaseScreen1;
    private readonly byte[] _rom;
    private readonly byte[] _memory = new byte[0x100000];
    private readonly int _ramEnd;
    private readonly Zx8302Peripheral _peripheral;

    public SinclairQlBus(byte[] rom, int ramBytes, Zx8302Peripheral peripheral)
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(peripheral);
        if (rom.Length != RomLength) throw new ArgumentException("QL ROM must be 48 KiB.", nameof(rom));
        if (ramBytes is not (128 * 1024 or 640 * 1024)) throw new ArgumentOutOfRangeException(nameof(ramBytes));
        _rom = rom.ToArray();
        _ramEnd = 0x20000 + ramBytes;
        _peripheral = peripheral;
    }

    public byte[] Memory => _memory;
    public int RamEnd => _ramEnd;

    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.UserData);

    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.UserData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address < RomLength) return _rom[address];
        if (address is >= IoStart and < IoStart + 0x100) return _peripheral.Read(address - IoStart);
        if (address >= Screen0Start && address < _ramEnd) return _memory[address];
        return 0xFF;
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address is >= IoStart and < IoStart + 0x100) { _peripheral.Write(address - IoStart, value); return; }
        if (address >= Screen0Start && address < _ramEnd) _memory[address] = value;
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) =>
        (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));

    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        WriteByte(address, (byte)(value >> 8), functionCode);
        WriteByte(address + 1, (byte)value, functionCode);
    }

    public byte AcknowledgeInterrupt(int level) => _peripheral.AcknowledgeInterrupt(level);
}
