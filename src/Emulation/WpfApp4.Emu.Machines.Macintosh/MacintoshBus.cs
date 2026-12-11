using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>24-bit Macintosh bus MVP: reset ROM overlay, persistent ROM alias and mirrored RAM.</summary>
public sealed class MacintoshBus : IM68kBus
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint RomAlias = 0x0040_0000;
    public const uint ViaBase = 0x00EF_E1FE;
    public const uint SccReadBase = 0x009F_FFF8;
    public const uint SccWriteBase = 0x00BF_FFF9;
    public const uint IwmBase = 0x00DF_E1FF;
    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly Via6522 _via;
    private readonly Scc8530 _scc;
    private readonly MacRtc _rtc;
    private readonly MacKeyboard? _keyboard;
    private readonly MacIwm _iwm;
    private readonly bool _ramAt600000; // 128K/512K only: $600000-$6FFFFF mirrors RAM (MAME mac128.cpp); the Plus map has none
    private bool _overlay = true;
    private Cpu68000? _cpu;

    public MacintoshBus(byte[] rom, int ramBytes, Via6522 via, Scc8530? scc = null, MacRtc? rtc = null, MacKeyboard? keyboard = null, MacIwm? iwm = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(via);
        if (rom.Length is not (64 * 1024 or 128 * 1024)) throw new ArgumentException("Mac ROM must be 64 or 128 KiB.", nameof(rom));
        if (ramBytes is not (128 * 1024 or 512 * 1024 or 1024 * 1024 or 4 * 1024 * 1024)) throw new ArgumentOutOfRangeException(nameof(ramBytes));
        _rom = rom.ToArray(); _ram = new byte[ramBytes]; _via = via; _scc = scc ?? new Scc8530(); _rtc = rtc ?? new MacRtc(20); _keyboard = keyboard; _iwm = iwm ?? new MacIwm(); _ramAt600000 = rom.Length == 64 * 1024;
        _via.PortAOutputChanged += UpdateOverlay;
        _via.PortAInput = 0xFF;
        _via.PortBInput = 0xFF;
        _via.PortBOutputChanged += UpdateRtc;
        Reset();
    }

    public byte[] Ram => _ram;
    public bool Overlay => _overlay;
    public MacIwm Iwm => _iwm;
    internal void AttachCpu(Cpu68000 cpu) { _cpu = cpu; UpdateInterrupt(); }
    internal void UpdateInterrupt() => _cpu?.SetInterruptLevel(_scc.Irq ? 2 : _via.Irq ? 1 : 0);
    public byte EffectivePortA => (byte)((_via.PortAOutput & _via.PortADirection) | (_via.PortAInput & ~_via.PortADirection));
    public void SetOverlay(bool enabled) => _overlay = enabled;
    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.UserData);
    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.UserData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address is >= 0x0080_0000 and <= 0x009F_FFFF)
        {
            byte value = (address & 1) == 0 ? ReadScc(address & 7) : (byte)0xFF;
            UpdateInterrupt();
            return value;
        }
        if (IsRomAlias(address)) return _rom[(int)((address - RomAlias) % (uint)_rom.Length)];
        if (_overlay && address < _rom.Length) return _rom[address];
        if (address < 0x0040_0000 || (_ramAt600000 && address is >= 0x0060_0000 and <= 0x006F_FFFF)) return _ram[address % (uint)_ram.Length];
        if (address is >= 0x00C0_0000 and <= 0x00DF_FFFF) { if ((address & 1) == 0) return 0xFF; _iwm.Sel = (EffectivePortA & 0x20) != 0; return _iwm.Read((int)(address >> 9)); }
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
        if (address is >= 0x00A0_0000 and <= 0x00BF_FFFF)
        {
            if ((address & 1) != 0) WriteScc((address - SccWriteBase) & 7, value);
            UpdateInterrupt();
            return;
        }
        if (address is >= 0x00C0_0000 and <= 0x00DF_FFFF) { if ((address & 1) != 0) { _iwm.Sel = (EffectivePortA & 0x20) != 0; _iwm.Write((int)(address >> 9), value); } return; }
        if (IsVia(address)) { if ((address & 1) == 0) { int register = (int)((address - ViaBase) >> 9); _via.Write((uint)register, value); if (register == 10) _keyboard?.HostWroteShiftRegister(value); UpdateRtc(_via.PortBOutput); } UpdateInterrupt(); return; }
        if ((!_overlay && address < 0x0040_0000) || (_ramAt600000 && address is >= 0x0060_0000 and <= 0x006F_FFFF)) _ram[address % (uint)_ram.Length] = value;
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) => (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));
    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    { WriteByte(address, (byte)(value >> 8), functionCode); WriteByte(address + 1, (byte)value, functionCode); }
    public byte AcknowledgeInterrupt(int level) => 0xFF;
    public void Reset() { _overlay = true; _rtc.ResetInterface(); _iwm.Reset(); }
    public void SyncRtcLines() => UpdateRtc(_via.PortBOutput);

    private static bool IsVia(uint address) => address is >= ViaBase and <= 0x00EF_FFFE && (address - ViaBase) % 0x200 == 0;
    private static bool IsRomAlias(uint address) => address >= RomAlias && address < RomAlias + 0x0010_0000;
    private byte ReadScc(uint offset) => (offset & 7) switch
    {
        0 => _scc.ReadControl(1),
        2 => _scc.ReadControl(0),
        4 => _scc.ReadData(1),
        6 => _scc.ReadData(0),
        _ => 0xFF,
    };
    private void WriteScc(uint offset, byte value)
    {
        switch (offset & 7)
        {
            case 0: _scc.WriteControl(1, value); break;
            case 2: _scc.WriteControl(0, value); break;
            case 4: _scc.WriteData(1, value); break;
            case 6: _scc.WriteData(0, value); break;
        }
    }
    private void UpdateOverlay(byte _) { _overlay = (EffectivePortA & 0x10) != 0; _iwm.Sel = (EffectivePortA & 0x20) != 0; }
    private void UpdateRtc(byte _)
    {
        _rtc.UpdatePortB(_via.PortBOutput, _via.PortBDirection);
        byte input = _via.PortBInput;
        _via.PortBInput = (byte)((input & 0xFE) | _rtc.DataInput);
    }
}
