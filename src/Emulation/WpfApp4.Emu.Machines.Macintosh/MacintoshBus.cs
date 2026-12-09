using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>24-bit Macintosh bus MVP: reset ROM overlay, persistent ROM alias and mirrored RAM.</summary>
public sealed class MacintoshBus : IM68kBus
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint RomAlias = 0x0040_0000;
    public const uint ViaBase = 0x00EF_E1FE;
    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly Via6522 _via;
    private bool _overlay = true;
    private Cpu68000? _cpu;

    public MacintoshBus(byte[] rom, int ramBytes, Via6522 via)
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(via);
        if (rom.Length is not (64 * 1024 or 128 * 1024)) throw new ArgumentException("Mac ROM must be 64 or 128 KiB.", nameof(rom));
        if (ramBytes is not (128 * 1024 or 512 * 1024 or 1024 * 1024 or 4 * 1024 * 1024)) throw new ArgumentOutOfRangeException(nameof(ramBytes));
        _rom = rom.ToArray(); _ram = new byte[ramBytes]; _via = via;
        _via.PortAOutputChanged += UpdateOverlay;
        _via.PortAInput = 0xFF;
        Reset();
    }

    public byte[] Ram => _ram;
    public bool Overlay => _overlay;
    internal void AttachCpu(Cpu68000 cpu) { _cpu = cpu; UpdateInterrupt(); }
    internal void UpdateInterrupt() => _cpu?.SetInterruptLevel(_via.Irq ? 1 : 0);
    public byte EffectivePortA => (byte)((_via.PortAOutput & _via.PortADirection) | (_via.PortAInput & ~_via.PortADirection));
    public void SetOverlay(bool enabled) => _overlay = enabled;
    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.UserData);
    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.UserData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (IsRomAlias(address)) return _rom[(int)((address - RomAlias) % (uint)_rom.Length)];
        if (_overlay && address < _rom.Length) return _rom[address];
        if (address < 0x0040_0000) return _ram[address % (uint)_ram.Length];
        if (IsVia(address))
        {
            byte value = (address & 1) == 0 ? _via.Read((address - ViaBase) >> 9) : (byte)0xFF;
            UpdateInterrupt();
            return value;
        }
        return 0xFF;
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (IsVia(address)) { if ((address & 1) == 0) _via.Write((address - ViaBase) >> 9, value); UpdateInterrupt(); return; }
        if (!_overlay && address < 0x0040_0000) _ram[address % (uint)_ram.Length] = value;
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) => (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));
    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    { WriteByte(address, (byte)(value >> 8), functionCode); WriteByte(address + 1, (byte)value, functionCode); }
    public byte AcknowledgeInterrupt(int level) => 0xFF;
    public void Reset() { _overlay = true; }

    private static bool IsVia(uint address) => address is >= ViaBase and <= 0x00EF_FFFE && (address - ViaBase) % 0x200 == 0;
    private static bool IsRomAlias(uint address) => address >= RomAlias && address < RomAlias + 0x0010_0000;
    private void UpdateOverlay(byte _) => _overlay = (EffectivePortA & 0x10) != 0;
}
