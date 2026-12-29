using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.M68000;

/// <summary>Optional 32-bit big-endian bus fast-path for 68EC020 aligned Chip RAM and I-cache line fills.</summary>
public interface IM68k32BitBus : IM68kBus
{
    uint ReadLongBigEndian(uint address, M68kFunctionCode functionCode);
    void WriteLongBigEndian(uint address, uint value, M68kFunctionCode functionCode);
}

public partial class Cpu68000
{
    internal ushort FetchExtensionWord()
    {
        var value = _ird;
        _ird = _irc;
        _irdHitCache = _ircHitCache;
        _pc = (_pc + 2) & 0x00FF_FFFF;
        _exceptionReturnPc = _pc;
        _irc = ReadProgramWord((_pc + 2) & 0x00FF_FFFF);
        _ircHitCache = _lastProgramFetchHitCache;
        return value;
    }
    internal uint FetchExtensionLong() => ((uint)FetchExtensionWord() << 16) | FetchExtensionWord();

    internal ushort ReadProgramWord(uint address)
    {
        var logicalAddress = address;
        address &= 0x00FF_FFFF;
        var fc = CurrentProgramFunctionCode;
        if ((address & 1) != 0) { RaiseAddressError(logicalAddress, false, fc); return 0; }
        var icacheTags = _icacheTags;
        if (icacheTags is not null && (_cacr & CacrEnable) != 0)
        {
            var index = (int)((address >> 2) & 0x3Fu);
            var tag = address & 0x00FF_FFFCu;
            var wordSlot = (index << 1) | (int)((address >> 1) & 1u);
            if (icacheTags[index] == tag)
            {
                _lastProgramFetchHitCache = true;
                return _icacheData![wordSlot];
            }
            _lastProgramFetchHitCache = false;
            var exceptionCyclesAtEntry = _exceptionCycles;
            if ((_cacr & CacrFreeze) == 0 && _m68k32BitBus is not null)
            {
                var line = _m68k32BitBus.ReadLongBigEndian(tag, fc);
                CheckBusError(tag, false, fc);
                if (!_shutdown && _exceptionCycles == exceptionCyclesAtEntry)
                {
                    var icacheData = _icacheData!;
                    var baseSlot = index << 1;
                    var hi = (ushort)(line >> 16);
                    var lo = (ushort)line;
                    icacheData[baseSlot] = hi;
                    icacheData[baseSlot | 1] = lo;
                    icacheTags[index] = tag;
                    return (address & 2) == 0 ? hi : lo;
                }
                return 0;
            }
            var value = ReadProgramWordFromBus(address, fc);
            if ((_cacr & CacrFreeze) == 0 && !_shutdown && _exceptionCycles == exceptionCyclesAtEntry)
            {
                var companionAddress = address ^ 2u;
                var companion = ReadProgramWordFromBus(companionAddress, fc);
                if (!_shutdown && _exceptionCycles == exceptionCyclesAtEntry)
                {
                    var icacheData = _icacheData!;
                    icacheData[wordSlot] = value;
                    icacheData[wordSlot ^ 1] = companion;
                    icacheTags[index] = tag;
                }
            }
            return value;
        }
        _lastProgramFetchHitCache = false;
        return ReadProgramWordFromBus(address, fc);
    }

    private ushort ReadProgramWordFromBus(uint address, M68kFunctionCode fc)
    {
        ushort value;
        if (_bus is IDirectBigEndianRamBus direct && address + 1 < direct.DirectRamEnd && address + 1 < direct.DirectRam.Length)
            value = BinaryPrimitives.ReadUInt16BigEndian(direct.DirectRam.AsSpan((int)address, 2));
        else if (_m68kBus is not null) value = _m68kBus.ReadWordBigEndian(address, fc);
        else value = (ushort)((_bus.Read(address) << 8) | _bus.Read((address + 1) & 0x00FF_FFFF));
        CheckBusError(address, false, fc);
        return value;
    }

    internal byte ReadByte(uint address, M68kFunctionCode? functionCode = null)
    {
        address &= 0x00FF_FFFF;
        var fc = functionCode ?? CurrentDataFunctionCode;
        var value = _m68kBus is not null ? _m68kBus.ReadByte(address, fc) : _bus.Read(address);
        CheckBusError(address, false, fc);
        return value;
    }

    internal void WriteByte(uint address, byte value, M68kFunctionCode? functionCode = null)
    {
        address &= 0x00FF_FFFF;
        var fc = functionCode ?? CurrentDataFunctionCode;
        if (_m68kBus is not null) _m68kBus.WriteByte(address, value, fc);
        else _bus.Write(address, value);
        CheckBusError(address, true, fc);
    }

    internal ushort ReadWord(uint address, M68kFunctionCode? functionCode = null)
    {
        var logicalAddress = address;
        address &= 0x00FF_FFFF;
        var fc = functionCode ?? CurrentDataFunctionCode;
        if ((address & 1) != 0)
        {
            if (!Is68020) { RaiseAddressError(logicalAddress, false, fc); return 0; }
            var exceptionCycles = _exceptionCycles;
            var high = ReadByte(address, fc);
            if (_shutdown || _exceptionCycles != exceptionCycles) return 0;
            var low = ReadByte((address + 1) & 0x00FF_FFFF, fc);
            return (ushort)((high << 8) | low);
        }
        ushort value;
        if (_bus is IDirectBigEndianRamBus direct && address + 1 < direct.DirectRamEnd && address + 1 < direct.DirectRam.Length)
            value = BinaryPrimitives.ReadUInt16BigEndian(direct.DirectRam.AsSpan((int)address, 2));
        else if (_m68kBus is not null) value = _m68kBus.ReadWordBigEndian(address, fc);
        else value = (ushort)((_bus.Read(address) << 8) | _bus.Read((address + 1) & 0x00FF_FFFF));
        CheckBusError(address, false, fc);
        return value;
    }

    internal void WriteWord(uint address, ushort value, M68kFunctionCode? functionCode = null)
    {
        var logicalAddress = address;
        address &= 0x00FF_FFFF;
        var fc = functionCode ?? CurrentDataFunctionCode;
        if ((address & 1) != 0)
        {
            if (!Is68020) { RaiseAddressError(logicalAddress, true, fc); return; }
            var exceptionCycles = _exceptionCycles;
            WriteByte(address, (byte)(value >> 8), fc);
            if (!_shutdown && _exceptionCycles == exceptionCycles) WriteByte((address + 1) & 0x00FF_FFFF, (byte)value, fc);
            return;
        }
        if (_bus is IDirectBigEndianRamBus direct && address + 1 < direct.DirectRamEnd && address + 1 < direct.DirectRam.Length)
            BinaryPrimitives.WriteUInt16BigEndian(direct.DirectRam.AsSpan((int)address, 2), value);
        else if (_m68kBus is not null) _m68kBus.WriteWordBigEndian(address, value, fc);
        else { _bus.Write(address, (byte)(value >> 8)); _bus.Write((address + 1) & 0x00FF_FFFF, (byte)value); }
        CheckBusError(address, true, fc);
    }

    internal uint ReadLong(uint address, M68kFunctionCode? functionCode = null)
    {
        if (_m68k32BitBus is not null)
        {
            var masked = address & 0x00FF_FFFF;
            if ((masked & 3) == 0)
            {
                var fc = functionCode ?? CurrentDataFunctionCode;
                var value = _m68k32BitBus.ReadLongBigEndian(masked, fc);
                CheckBusError(masked, false, fc);
                return value;
            }
        }
        var exceptionCycles = _exceptionCycles;
        var high = ReadWord(address, functionCode);
        if (_shutdown || _exceptionCycles != exceptionCycles) return 0;
        return ((uint)high << 16) | ReadWord((address + 2) & 0x00FF_FFFF, functionCode);
    }

    private uint ReadLongPreDecrement(uint address)
    {
        if (!Is68020 && (address & 1) != 0) { RaiseAddressError(address, false, CurrentDataFunctionCode); return 0; }
        if (_m68k32BitBus is not null)
        {
            var masked = address & 0x00FF_FFFF;
            if ((masked & 3) == 0)
            {
                var fc = CurrentDataFunctionCode;
                var value = _m68k32BitBus.ReadLongBigEndian(masked, fc);
                CheckBusError(masked, false, fc);
                return value;
            }
        }
        var exceptionCycles = _exceptionCycles;
        var low = ReadWord((address + 2) & 0x00FF_FFFF);
        if (_shutdown || _exceptionCycles != exceptionCycles) return 0;
        var high = ReadWord(address);
        return (uint)high << 16 | low;
    }

    internal void WriteLong(uint address, uint value, M68kFunctionCode? functionCode = null)
    {
        if (_m68k32BitBus is not null)
        {
            var masked = address & 0x00FF_FFFF;
            if ((masked & 3) == 0)
            {
                var fc = functionCode ?? CurrentDataFunctionCode;
                _m68k32BitBus.WriteLongBigEndian(masked, value, fc);
                CheckBusError(masked, true, fc);
                return;
            }
        }
        var exceptionCycles = _exceptionCycles;
        WriteWord(address, (ushort)(value >> 16), functionCode);
        if (!_shutdown && _exceptionCycles == exceptionCycles) WriteWord((address + 2) & 0x00FF_FFFF, (ushort)value, functionCode);
    }


    private void WriteLongPreDecrement(uint address, uint value)
    {
        if (!Is68020 && (address & 1) != 0) { RaiseAddressError(address, true, CurrentDataFunctionCode); return; }
        if (_m68k32BitBus is not null)
        {
            var masked = address & 0x00FF_FFFF;
            if ((masked & 3) == 0)
            {
                var fc = CurrentDataFunctionCode;
                _m68k32BitBus.WriteLongBigEndian(masked, value, fc);
                CheckBusError(masked, true, fc);
                return;
            }
        }
        var exceptionCycles = _exceptionCycles;
        WriteWord((address + 2) & 0x00FF_FFFF, (ushort)value);
        if (!_shutdown && _exceptionCycles == exceptionCycles) WriteWord(address, (ushort)(value >> 16));
    }


    private void CheckBusError(uint address, bool write, M68kFunctionCode functionCode)
    {
        if (_m68kBus?.ConsumeBusError() == true) RaiseBusError(address, write, functionCode);
    }
}
