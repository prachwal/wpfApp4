namespace WpfApp4.Emu.Cpu.M68000;

public sealed partial class Cpu68000
{
    private const ushort ExtendFlag = 0x10, NegativeFlag = 0x08, ZeroFlag = 0x04, OverflowFlag = 0x02, CarryFlag = 0x01;

    private bool TryExecuteAlu(ushort opcode, out int cycles)
    {
        var top = opcode >> 12;
        var sizeCode = (opcode >> 6) & 3;
        var size = sizeCode switch { 0 => 1, 1 => 2, 2 => 4, _ => 0 };
        var exceptionCyclesAtEntry = _exceptionCycles;
        if (top == 0 && (opcode & 0xF100) != 0x0100 && (opcode & 0xFF00) != 0x0800 && (opcode & 0x003F) != 0x003C && ((opcode >> 6) & 3) != 3)
        {
            var operation = (opcode >> 9) & 7;
            if (operation is not (0 or 1 or 2 or 3 or 5 or 6)) { cycles = 0; return false; }
            size = sizeCode switch { 0 => 1, 1 => 2, _ => 4 };
            var immediate = size switch { 1 => ReadImmediateByte(), 2 => FetchExtensionWord(), _ => FetchExtensionLong() };
            var mode = (opcode >> 3) & 7; var register = opcode & 7;
            var destination = ReadEaOnce(mode, register, size, out var destinationAddress);
            if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 8 + EffectiveAddressCycles(mode, register, size); return true; }
            var result = operation switch
            {
                0 => destination | immediate,
                1 => destination & immediate,
                2 => Subtract(destination, immediate, 0, size, true),
                3 => Add(destination, immediate, 0, size, true),
                5 => destination ^ immediate,
                _ => Subtract(destination, immediate, 0, size, false)
            };
            if (operation is 0 or 1 or 5) SetLogicFlags(result, size);
            if (operation != 6) WriteEaOnce(mode, register, size, result, destinationAddress);
            cycles = operation == 6
                ? mode == 0 ? size == 4 ? 14 : 8 : (size == 4 ? 12 : 8) + EffectiveAddressCycles(mode, register, size)
                : mode == 0 ? (size == 4 ? 16 : 8) : (size == 4 ? 20 : 12) + EffectiveAddressCycles(mode, register, size);
            return true;
        }

        if (top is 8 or 9 or 11 or 12 or 13)
        {
            if (size == 0) { cycles = 0; return false; }
            var direction = (opcode & 0x0100) != 0;
            var operation = (opcode >> 8) & 0xF;
            if (((opcode >> 6) & 3) is 3)
            {
                // DIV and MUL word forms.
                var mode = (opcode >> 3) & 7; var eaReg = opcode & 7;
                var source = ReadEffectiveAddress(mode, eaReg, 2);
                var destinationReg = (opcode >> 9) & 7;
                if (top == 12)
                {
                    var product = (opcode & 0x0100) == 0
                        ? _dataAddress[destinationReg] * source
                        : (uint)((int)(short)_dataAddress[destinationReg] * (short)source);
                    _dataAddress[destinationReg] = product; SetLogicFlags(product, 4); cycles = 38;
                }
                else if (top == 8)
                {
                    if (source == 0) RaiseException(5);
                    else if ((opcode & 0x0100) == 0)
                    {
                        var dividend = _dataAddress[destinationReg]; var quotient = dividend / source; var remainder = dividend % source;
                        if (quotient > 0xFFFF) SetFlag(OverflowFlag, true);
                        else { _dataAddress[destinationReg] = remainder << 16 | quotient; SetLogicFlags(quotient, 2); }
                    }
                    else
                    {
                        var dividend = (int)_dataAddress[destinationReg]; var divisor = (short)source;
                        var quotient = (long)dividend / divisor; var remainder = dividend % divisor;
                        if (quotient is < short.MinValue or > short.MaxValue) SetFlag(OverflowFlag, true);
                        else { _dataAddress[destinationReg] = (uint)((ushort)remainder << 16 | (ushort)(short)quotient); SetLogicFlags((uint)quotient, 2); }
                    }
                    cycles = 140;
                }
                else { cycles = 0; return false; }
                return true;
            }
            var reg = (opcode >> 9) & 7;
            var eaMode = (opcode >> 3) & 7; var eaRegister = opcode & 7;
            var isCompare = top == 11 && !direction;
            var op = top switch { 8 => direction ? 1 : 0, 9 => direction ? 3 : 2, 12 => direction ? 5 : 4, 13 => direction ? 7 : 6, 11 => direction ? 9 : 8, _ => -1 };
            if (op < 0) { cycles = 0; return false; }
            if (!direction || isCompare)
            {
                var source = ReadEffectiveAddress(eaMode, eaRegister, size);
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = (size == 4 ? 0 : 4) + EffectiveAddressCycles(eaMode, eaRegister, size); return true; }
                var target = _dataAddress[reg] & Mask(size);
                var value = op switch { 0 => target | source, 2 => Subtract(target, source, 0, size, true), 4 => target & source, 6 => Add(target, source, 0, size, true), 8 => Subtract(target, source, 0, size, false), _ => target ^ source };
                if (op is 0 or 4 or 9) SetLogicFlags(value, size);
                if (!isCompare) _dataAddress[reg] = Merge(_dataAddress[reg], value, size);
            }
            else
            {
                var source = _dataAddress[reg] & Mask(size);
                var target = ReadEaOnce(eaMode, eaRegister, size, out var targetAddress);
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = eaMode == 4 ? 10 : 8 + MovemAddressCycles(eaMode, eaRegister); return true; }
                var value = op switch { 1 => target | source, 3 => Subtract(target, source, 0, size, true), 5 => target & source, 7 => Add(target, source, 0, size, true), _ => target ^ source };
                if (op is 1 or 5 or 9) SetLogicFlags(value, size);
                WriteEaOnce(eaMode, eaRegister, size, value, targetAddress);
            }
            cycles = direction
                ? eaMode == 0 ? size == 4 ? 8 : 4 : (size == 4 ? 12 : 8) + EffectiveAddressCycles(eaMode, eaRegister, size)
                : (eaMode is 0 or 1 ? size == 4 ? isCompare ? 6 : 8 : 4 : eaMode == 7 && eaRegister == 4 ? size == 4 ? isCompare ? 6 : 8 : 4 : size == 4 ? 6 : 4) + EffectiveAddressCycles(eaMode, eaRegister, size);
            return true;
        }

        cycles = 0;
        return false;
    }

    private byte ReadImmediateByte() => (byte)FetchExtensionWord();
    private static uint Mask(int size) => size switch { 1 => 0xFF, 2 => 0xFFFF, _ => uint.MaxValue };
    private static uint Merge(uint oldValue, uint value, int size) { var mask = Mask(size); return oldValue & ~mask | value & mask; }
    private void SetFlag(ushort flag, bool set) => _sr = (ushort)(set ? _sr | flag : _sr & ~flag);
    private void SetLogicFlags(uint value, int size)
    {
        var mask = Mask(size); var sign = 1u << (size * 8 - 1); value &= mask;
        _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag | CarryFlag));
        if (value == 0) _sr |= ZeroFlag;
        if ((value & sign) != 0) _sr |= NegativeFlag;
    }
    private uint Add(uint left, uint right, uint extend, int size, bool affectExtend)
    {
        var mask = Mask(size); var sign = 1u << (size * 8 - 1); var sum = (ulong)(left & mask) + (right & mask) + extend; var result = (uint)sum & mask;
        var carry = sum > mask; var overflow = (~(left ^ right) & (left ^ result) & sign) != 0;
        SetLogicFlags(result, size); SetFlag(CarryFlag, carry); SetFlag(OverflowFlag, overflow); if (affectExtend) SetFlag(ExtendFlag, carry);
        return result;
    }
    private uint Subtract(uint left, uint right, uint extend, int size, bool affectExtend)
    {
        var mask = Mask(size); var sign = 1u << (size * 8 - 1); var a = left & mask; var b = (right & mask) + extend; var result = (a - b) & mask;
        var borrow = (ulong)a < b; var overflow = ((a ^ right) & (a ^ result) & sign) != 0;
        SetLogicFlags(result, size); SetFlag(CarryFlag, borrow); SetFlag(OverflowFlag, overflow); if (affectExtend) SetFlag(ExtendFlag, borrow);
        return result;
    }
}
