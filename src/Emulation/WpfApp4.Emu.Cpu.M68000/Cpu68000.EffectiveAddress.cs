using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.M68000;

public sealed partial class Cpu68000
{
    internal uint DecodeEffectiveAddress(int mode, int register, int size, bool addressOnly = false)
    {
        var step = size == 1 && register == 7 ? 2u : (uint)size;
        return mode switch
        {
            2 => _dataAddress[8 + register],
            3 => PostIncrement(register, step),
            4 => PreDecrement(register, step),
            5 => unchecked(_dataAddress[8 + register] + (uint)(int)(short)FetchExtensionWord()),
            6 => IndexedAddress(_dataAddress[8 + register]),
            7 when register == 0 => (uint)(int)(short)FetchExtensionWord(),
            7 when register == 1 => FetchExtensionLong(),
            7 when register == 2 => PcDisplacement(),
            7 when register == 3 => IndexedAddress(_pc, CurrentProgramFunctionCode),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), "EA mode does not address memory.")
        };
    }

    internal uint ReadEffectiveAddress(int mode, int register, int size)
    {
        if (mode == 0) return _dataAddress[register] & SizeMask(size);
        if (mode == 1) return _dataAddress[8 + register] & SizeMask(size);
        if (mode == 7 && register == 4)
            return size switch { 1 => (uint)(FetchExtensionWord() & 0xFF), 2 => FetchExtensionWord(), 4 => FetchExtensionLong(), _ => 0u };
        var oldAddressRegister = mode is 3 or 4 ? _dataAddress[8 + register] : 0;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var address = DecodeEffectiveAddress(mode, register, size);
        M68kFunctionCode? functionCode = mode == 7 && register is 2 or 3 ? CurrentProgramFunctionCode : null;
        uint value = size switch { 1 => ReadByte(address, functionCode), 2 => ReadWord(address, functionCode), 4 => mode == 4 ? ReadLongPreDecrement(address) : ReadLong(address, functionCode), _ => 0 };
        // A7 is left alone: the group-0 frame the fault just pushed lives at the supervisor A7, and the user A7 was
        // already banked into USP, so writing A7 here would replace the stack pointer the handler has to return through.
        if (_exceptionCycles != exceptionCyclesAtEntry && mode == 3 && size == 4 && register != 7)
        {
            _dataAddress[8 + register] = oldAddressRegister;
        }
        return value;
    }

    internal void WriteEffectiveAddress(int mode, int register, int size, uint value)
    {
        var mask = SizeMask(size);
        if (mode == 0) { _dataAddress[register] = (_dataAddress[register] & ~mask) | (value & mask); return; }
        if (mode == 1 && size != 1) { _dataAddress[8 + register] = size == 2 ? (uint)(int)(short)value : value; return; }
        var oldAddressRegister = mode is 3 or 4 ? _dataAddress[8 + register] : 0;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var address = DecodeEffectiveAddress(mode, register, size);
        switch (size)
        {
            case 1: WriteByte(address, (byte)value); break;
            case 2: WriteWord(address, (ushort)value); break;
            case 4 when mode == 4 && _moveDestinationWrite && (address & 1) != 0 && !Is68020:
                RaiseAddressError(unchecked(address + 2), true, CurrentDataFunctionCode);
                break;
            case 4 when mode == 4: WriteLongPreDecrement(address, value); break;
            case 4: WriteLong(address, value); break;
        }
        if (_exceptionCycles != exceptionCyclesAtEntry && mode == 3 && (size == 4 || _moveDestinationWrite && size == 2) && register != 7)
        {
            _dataAddress[8 + register] = oldAddressRegister;
        }
        else if (_exceptionCycles != exceptionCyclesAtEntry && mode == 4 && _moveDestinationWrite && size == 4 && register != 7)
        {
            // A7 is never rolled back on a fault: the exception frame was pushed through the supervisor A7 (the user A7
            // is already in USP), so restoring it here would hand the handler a stack pointer that still points into the
            // page that just faulted - the Lisa OS grows a stack exactly this way and would double fault.
            _dataAddress[8 + register] = oldAddressRegister;
        }
    }

    private uint PostIncrement(int register, uint amount)
    {
        var index = 8 + register;
        var address = _dataAddress[index];
        _dataAddress[index] = unchecked(address + amount);
        if (register == 7) SyncStackPointer();
        return address;
    }

    private uint PreDecrement(int register, uint amount)
    {
        var index = 8 + register;
        _dataAddress[index] = unchecked(_dataAddress[index] - amount);
        if (register == 7) SyncStackPointer();
        return _dataAddress[index];
    }
    private uint PcDisplacement() => unchecked(_pc + (uint)(int)(short)FetchExtensionWord());
    private uint IndexedAddress(uint baseAddress, M68kFunctionCode? indirectFunctionCode = null)
    {
        var extension = FetchExtensionWord();
        var index = _dataAddress[((extension >> 12) & 7) + ((extension & 0x8000) != 0 ? 8 : 0)];
        if ((extension & 0x0800) == 0) index = (uint)(int)(short)index;
        if (!Is68020)
        {
            return unchecked(baseAddress + (uint)(int)(sbyte)extension + index);
        }
        var scale = (extension >> 9) & 3;
        if ((extension & 0x0100) == 0)
        {
            return unchecked(baseAddress + (uint)(int)(sbyte)extension + (index << scale));
        }
        // Full format extension word (MC68EC020)
        var baseSuppress = (extension & 0x0080) != 0;
        var indexSuppress = (extension & 0x0040) != 0;
        var bdSize = (extension >> 4) & 3;
        var iis = extension & 7;
        var bd = bdSize switch
        {
            2 => (uint)(int)(short)FetchExtensionWord(),
            3 => FetchExtensionLong(),
            _ => 0u
        };
        var baseValue = baseSuppress ? 0u : baseAddress;
        var indexValue = indexSuppress ? 0u : (index << scale);
        if (iis == 0)
        {
            return unchecked(baseValue + bd + indexValue);
        }
        var postIndexed = iis >= 5;
        var odSize = postIndexed ? iis - 4 : iis;
        var od = odSize switch
        {
            2 => (uint)(int)(short)FetchExtensionWord(),
            3 => FetchExtensionLong(),
            _ => 0u
        };
        var pointerAddress = postIndexed ? unchecked(baseValue + bd) : unchecked(baseValue + bd + indexValue);
        var pointer = ReadLong(pointerAddress, indirectFunctionCode);
        return postIndexed ? unchecked(pointer + indexValue + od) : unchecked(pointer + od);
    }
    private static uint SizeMask(int size) => size switch { 1 => 0xFF, 2 => 0xFFFF, _ => uint.MaxValue };
}
