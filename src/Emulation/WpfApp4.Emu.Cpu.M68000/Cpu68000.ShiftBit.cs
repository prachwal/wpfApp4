namespace WpfApp4.Emu.Cpu.M68000;

public sealed partial class Cpu68000
{
    private bool TryExecuteShiftBit(ushort opcode, out int cycles)
    {
        if ((opcode & 0xF000) == 0xE000)
        {
            if (Is68020 && (opcode & 0xF8C0) == 0xE8C0)
            {
                return ExecuteBitfield(opcode, out cycles);
            }
            var sizeCode = (opcode >> 6) & 3;
            if (sizeCode == 3)
            {
                var mode = (opcode >> 3) & 7; var reg = opcode & 7;
                if (mode == 0) { _dataAddress[reg] = (_dataAddress[reg] << 16) | (_dataAddress[reg] >> 16); SetResultFlags(_dataAddress[reg], 4); cycles = 4; return true; }
                if (mode == 1) { cycles = 0; return false; }
                var exceptionCyclesAtEntry = _exceptionCycles;
                var address = DecodeEffectiveAddress(mode, reg, 2);
                var value = ReadWord(address);
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 4 + EffectiveAddressCycles(mode, reg, 2); return true; }
                var type = (opcode >> 9) & 3; var left = (opcode & 0x0100) != 0;
                var result = Shift(value, 2, type, left, 1);
                WriteWord(address, (ushort)result); cycles = 8 + EffectiveAddressCycles(mode, reg, 2); return true;
            }
            var size = sizeCode + 1; var target = opcode & 7; var mask = size switch { 1 => 0xFFu, 2 => 0xFFFFu, _ => uint.MaxValue };
            var count = (opcode & 0x20) != 0 ? (int)(_dataAddress[(opcode >> 9) & 7] & 63) : ((opcode >> 9) & 7);
            if ((opcode & 0x20) == 0 && count == 0) count = 8;
            var opType = (opcode >> 3) & 3; var isLeft = (opcode & 0x0100) != 0;
            _dataAddress[target] = (_dataAddress[target] & ~mask) | Shift(_dataAddress[target] & mask, size, opType, isLeft, count);
            cycles = Is68020 ? 4 : (sizeCode == 2 ? 8 : 6) + count * 2; return true;
        }

        if ((opcode & 0xF100) == 0x0100 || (opcode & 0xFF00) == 0x0800)
        {
            var immediate = (opcode & 0xFF00) == 0x0800;
            var bit = immediate ? FetchExtensionWord() : (ushort)_dataAddress[(opcode >> 9) & 7];
            var operation = (opcode >> 6) & 3;
            var mode = (opcode >> 3) & 7; var reg = opcode & 7;
            var registerDestination = mode == 0;
            var size = registerDestination ? 4 : 1;
            if (!registerDestination && !(IsDataAlterable(mode, reg) || operation == 0 && mode == 7 && reg <= 4)) { cycles = 0; return false; }
            var exceptionCyclesAtEntry = _exceptionCycles;
            var value = ReadEaOnce(mode, reg, size, out var address);
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = (operation == 0 ? immediate ? 8 : 4 : immediate ? 12 : 8) + EffectiveAddressCycles(mode, reg, size);
                return true;
            }
            var bitNumber = (int)(bit % (registerDestination ? 32 : 8));
            var mask = 1u << bitNumber;
            var bitWasSet = (value & mask) != 0;
            SetFlag(ZeroFlag, !bitWasSet);
            var result = operation switch { 1 => value ^ mask, 2 => value & ~mask, 3 => value | mask, _ => value };
            if (operation != 0) WriteEaOnce(mode, reg, size, result, address);
            cycles = registerDestination
                ? (operation == 0 ? immediate ? 10 : 6 : (operation == 2 ? immediate ? 12 : 8 : immediate ? 10 : 6) + (bitNumber >= 16 ? 2 : 0))
                : (operation == 0 ? immediate ? 8 : 4 : immediate ? 12 : 8) + EffectiveAddressCycles(mode, reg, size) + (operation == 0 && mode == 7 && reg == 4 ? 2 : 0);
            return true;
        }

        cycles = 0;
        return false;
    }

    private uint Shift(uint value, int size, int type, bool left, int count)
    {
        var mask = size == 1 ? 0xFFu : size == 2 ? 0xFFFFu : uint.MaxValue;
        var sign = size == 1 ? 0x80u : size == 2 ? 0x8000u : 0x80000000u;
        value &= mask;
        var carry = count == 0 && type == 2 && (_sr & ExtendFlag) != 0;
        var overflow = false;
        for (var i = 0; i < count; i++)
        {
            var oldSign = (value & sign) != 0;
            if (left)
            {
                carry = oldSign;
                value = (value << 1) & mask;
                if (type == 2 && (_sr & ExtendFlag) != 0) value |= 1;
                else if (type == 3 && carry) value |= 1;
                if (type == 0 && oldSign != ((value & sign) != 0)) overflow = true;
            }
            else
            {
                carry = (value & 1) != 0;
                if (type == 0) value = (value >> 1) | (oldSign ? sign : 0);
                else value >>= 1;
                if (type == 2 && (_sr & ExtendFlag) != 0) value |= sign;
                else if (type == 3 && carry) value |= sign;
            }
            value &= mask;
            if (type is 0 or 1 or 2) SetFlag(ExtendFlag, carry);
        }
        SetResultFlags(value, size);
        SetFlag(CarryFlag, carry);
        SetFlag(OverflowFlag, overflow);
        return value;
    }

    private void SetResultFlags(uint value, int size)
    {
        var mask = size == 1 ? 0xFFu : size == 2 ? 0xFFFFu : uint.MaxValue;
        var sign = size == 1 ? 0x80u : size == 2 ? 0x8000u : 0x80000000u;
        value &= mask;
        _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag));
        if (value == 0) _sr |= ZeroFlag;
        if ((value & sign) != 0) _sr |= NegativeFlag;
    }
}
