namespace WpfApp4.Emu.Cpu.M68000;

public partial class Cpu68000
{
    private bool TryExecuteAluExtra(ushort opcode, out int cycles)
    {
        if (TryExecuteStatusImmediate(opcode, out cycles)) return true;
        if (TryExecuteQuick(opcode, out cycles)) return true;
        if (TryExecuteAddressArithmetic(opcode, out cycles)) return true;
        if (TryExecuteExtendArithmetic(opcode, out cycles)) return true;
        if (TryExecuteDecimal(opcode, out cycles)) return true;
        if (TryExecuteUnary(opcode, out cycles)) return true;
        if (TryExecuteCompareMemory(opcode, out cycles)) return true;
        if (TryExecuteMultiplyDivide(opcode, out cycles)) return true;
        cycles = 0;
        return false;
    }

    private bool TryExecuteStatusImmediate(ushort opcode, out int cycles)
    {
        var operation = opcode;
        if (operation is not (0x003C or 0x007C or 0x023C or 0x027C or 0x0A3C or 0x0A7C))
        {
            cycles = 0;
            return false;
        }

        var immediate = FetchExtensionWord();
        var isSr = (operation & 0x0040) != 0;
        if (isSr && !Supervisor)
        {
            RaiseException(8);
            cycles = 34;
            return true;
        }

        var old = isSr ? _sr : (ushort)(_sr & 0x1F);
        var value = (operation & 0x0F00) switch
        {
            0x0000 => (ushort)(old | immediate),
            0x0200 => (ushort)(old & immediate),
            _ => (ushort)(old ^ immediate)
        };
        if (isSr) SetStatusRegister(value);
        else _sr = (ushort)((_sr & 0xFFE0) | (value & 0x1F));
        cycles = isSr ? 20 : 20;
        return true;
    }

    private bool TryExecuteQuick(ushort opcode, out int cycles)
    {
        if ((opcode & 0xF000) != 0x5000 || ((opcode >> 6) & 3) == 3)
        {
            cycles = 0;
            return false;
        }

        var size = 1 << ((opcode >> 6) & 3);
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var amount = (uint)((opcode >> 9) & 7);
        if (amount == 0) amount = 8;
        var subtract = (opcode & 0x0100) != 0;
        if (mode == 1)
        {
            if (size == 1) { cycles = 0; return false; }
            _dataAddress[8 + register] = subtract
                ? _dataAddress[8 + register] - amount
                : _dataAddress[8 + register] + amount;
            if (register == 7) SyncStackPointer();
            cycles = Is68020 ? 4 : 8;
            return true;
        }

        if (!IsDataAlterable(mode, register)) { cycles = 0; return false; }
        var exceptionCyclesAtEntry = _exceptionCycles;
        var old = ReadEaOnce(mode, register, size, out var address);
        if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = (size == 4 ? 0 : 4) + EffectiveAddressCycles(mode, register, size); return true; }
        var result = subtract ? Subtract(old, amount, 0, size, true) : Add(old, amount, 0, size, true);
        WriteEaOnce(mode, register, size, result, address);
        var longSize = !Is68020 && size == 4;
        cycles = mode == 0 ? (longSize ? 8 : 4) : (longSize ? 12 : 8) + EffectiveAddressCyclesForCpu(mode, register, size);
        return true;
    }

    private bool TryExecuteAddressArithmetic(ushort opcode, out int cycles)
    {
        var top = opcode >> 12;
        var opMode = (opcode >> 6) & 7;
        if (top is not (9 or 11 or 13) || opMode is not (3 or 7))
        {
            cycles = 0;
            return false;
        }

        var size = opMode == 3 ? 2 : 4;
        var eaMode = (opcode >> 3) & 7;
        var eaRegister = opcode & 7;
        if (eaMode != 1 && !IsDataSource(eaMode, eaRegister)) { cycles = 0; return false; }
        var baseCycles = Is68020 ? 4 : top == 11 ? 6 : size == 4 && eaMode is not (0 or 1) && !(eaMode == 7 && eaRegister == 4) ? 6 : 8;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var source = ReadEffectiveAddress(eaMode, eaRegister, size);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = baseCycles + EffectiveAddressCycles(eaMode, eaRegister, size) - (size == 4 ? 6 : 4)
                + (top == 11 && size == 2 ? 2 : 0);
            return true;
        }
        if (size == 2) source = (uint)(int)(short)source;
        var destination = (opcode >> 9) & 7;
        if (top == 11)
        {
            _ = Subtract(_dataAddress[8 + destination], source, 0, 4, false);
        }
        else if (top == 9)
        {
            _dataAddress[8 + destination] -= source;
        }
        else
        {
            _dataAddress[8 + destination] += source;
        }
        if (top != 11 && destination == 7) SyncStackPointer();
        cycles = baseCycles + EffectiveAddressCyclesForCpu(eaMode, eaRegister, size);
        return true;
    }

    private bool TryExecuteExtendArithmetic(ushort opcode, out int cycles)
    {
        var top = opcode >> 12;
        if (top is not (9 or 13) || (opcode & 0x0130) != 0x0100 || ((opcode >> 6) & 3) == 3)
        {
            cycles = 0;
            return false;
        }

        var size = 1 << ((opcode >> 6) & 3);
        var sourceRegister = opcode & 7;
        var destinationRegister = (opcode >> 9) & 7;
        var memory = (opcode & 8) != 0;
        uint source;
        uint destination;
        if (memory)
        {
            var sourceAddressRegister = 8 + sourceRegister;
            var sourceAddressBefore = _dataAddress[sourceAddressRegister];
            var exceptionCyclesAtEntry = _exceptionCycles;
            var sourceAddress = DecodeEffectiveAddress(4, sourceRegister, size);
            if (size == 4 && (sourceAddress & 1) != 0 && !Is68020)
            {
                RaiseAddressError(unchecked(sourceAddress + 2), false, CurrentDataFunctionCode);
                source = 0;
            }
            else source = size switch { 1 => ReadByte(sourceAddress), 2 => ReadWord(sourceAddress), _ => ReadLongPreDecrement(sourceAddress) };
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                if (size == 4)
                {
                    _dataAddress[sourceAddressRegister] = sourceAddressBefore;
                    if (sourceRegister == 7) SyncStackPointer();
                }
                cycles = 10;
                return true;
            }
            var destinationAddressRegister = 8 + destinationRegister;
            var destinationAddressBefore = _dataAddress[destinationAddressRegister];
            exceptionCyclesAtEntry = _exceptionCycles;
            var destinationAddress = DecodeEffectiveAddress(4, destinationRegister, size);
            if (size == 4 && (destinationAddress & 1) != 0 && !Is68020)
            {
                RaiseAddressError(unchecked(destinationAddress + 2), false, CurrentDataFunctionCode);
                destination = 0;
            }
            else destination = size switch { 1 => ReadByte(destinationAddress), 2 => ReadWord(destinationAddress), _ => ReadLongPreDecrement(destinationAddress) };
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                if (size == 4)
                {
                    _dataAddress[destinationAddressRegister] = destinationAddressBefore;
                    if (destinationRegister == 7) SyncStackPointer();
                }
                cycles = size == 4 ? 18 : 14;
                return true;
            }
            var resultMemory = ExtendResult(top == 13, destination, source, size);
            switch (size) { case 1: WriteByte(destinationAddress, (byte)resultMemory); break; case 2: WriteWord(destinationAddress, (ushort)resultMemory); break; default: WriteLongPreDecrement(destinationAddress, resultMemory); break; }
            cycles = size == 4 ? 30 : 18;
        }
        else
        {
            source = _dataAddress[sourceRegister] & SizeMask(size);
            destination = _dataAddress[destinationRegister] & SizeMask(size);
            var result = ExtendResult(top == 13, destination, source, size);
            _dataAddress[destinationRegister] = (_dataAddress[destinationRegister] & ~SizeMask(size)) | result;
            cycles = size == 4 ? 8 : 4;
        }
        return true;
    }

    private uint ExtendResult(bool add, uint destination, uint source, int size)
    {
        var oldZero = (_sr & ZeroFlag) != 0;
        var extend = (_sr & ExtendFlag) != 0 ? 1u : 0u;
        var result = add ? Add(destination, source, extend, size, true) : Subtract(destination, source, extend, size, true);
        if (result == 0 && oldZero) SetFlag(ZeroFlag, true);
        else if (result == 0) SetFlag(ZeroFlag, false);
        return result;
    }

    private bool TryExecuteDecimal(ushort opcode, out int cycles)
    {
        var top = opcode >> 12;
        if (top is not (8 or 12) || (opcode & 0xF1F0) != (top == 8 ? 0x8100 : 0xC100))
        {
            cycles = 0;
            return false;
        }

        var sourceReg = opcode & 7;
        var destinationReg = (opcode >> 9) & 7;
        var memory = (opcode & 8) != 0;
        byte source;
        byte destination;
        uint destinationAddress = 0;
        if (memory)
        {
            var sourceAddress = DecodeEffectiveAddress(4, sourceReg, 1);
            source = ReadByte(sourceAddress);
            destinationAddress = DecodeEffectiveAddress(4, destinationReg, 1);
            destination = ReadByte(destinationAddress);
        }
        else
        {
            source = (byte)_dataAddress[sourceReg];
            destination = (byte)_dataAddress[destinationReg];
        }

        var oldZero = (_sr & ZeroFlag) != 0;
        var extend = (_sr & ExtendFlag) != 0 ? 1 : 0;
        var isAdd = top == 12;
        int adjusted;
        int binary;
        bool carry;
        if (isAdd)
        {
            binary = destination + source + extend;
            adjusted = binary;
            if ((destination & 0x0F) + (source & 0x0F) + extend > 9) adjusted += 0x06;
            carry = adjusted > 0x9F;
            if (carry) adjusted += 0x60;
        }
        else
        {
            binary = destination - source - extend;
            adjusted = binary;
            if ((destination & 0x0F) - (source & 0x0F) - extend < 0) adjusted -= 0x06;
            carry = binary < 0;
            if (carry) adjusted -= 0x60;
            carry = ((ushort)adjusted & 0x300) != 0;
        }
        var result = (byte)adjusted;
        SetFlag(ExtendFlag, carry);
        SetFlag(CarryFlag, carry);
        SetFlag(ZeroFlag, oldZero && result == 0);
        SetFlag(NegativeFlag, (result & 0x80) != 0);
        var binaryResult = (byte)binary;
        var overflow = isAdd
            ? (result & 0x80) != 0 && (binaryResult & 0x80) == 0
            : (result & 0x80) == 0 && (binaryResult & 0x80) != 0;
        SetFlag(OverflowFlag, overflow);
        if (memory) WriteByte(destinationAddress, result);
        else _dataAddress[destinationReg] = (_dataAddress[destinationReg] & 0xFFFF_FF00) | result;
        cycles = memory ? 18 : 6;
        return true;
    }

    private bool TryExecuteUnary(ushort opcode, out int cycles)
    {
        var operation = opcode & 0xFF00;
        var sizeCode = (opcode >> 6) & 3;
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        var size = sizeCode == 3 ? 0 : 1 << sizeCode;

        if ((opcode & 0xFFC0) == 0x4AC0)
        {
            if (!IsDataAlterable(mode, register)) { cycles = 0; return false; }
            var old = ReadEaOnce(mode, register, 1, out var address);
            SetLogicFlags(old, 1);
            WriteEaOnce(mode, register, 1, old | 0x80, address);
            cycles = mode == 0 ? 4 : 10 + EffectiveAddressCycles(mode, register, 1);
            return true;
        }

        if ((opcode & 0xFFC0) == 0x4800)
        {
            if (!IsDataAlterable(mode, register)) { cycles = 0; return false; }
            var old = ReadEaOnce(mode, register, 1, out var address);
            var oldZero = (_sr & ZeroFlag) != 0;
            var value = BcdSub(0, (byte)old, (_sr & ExtendFlag) != 0 ? 1 : 0, out var carry, out var overflow);
            SetFlag(ExtendFlag, carry); SetFlag(CarryFlag, carry); SetFlag(ZeroFlag, oldZero && value == 0);
            SetFlag(NegativeFlag, (value & 0x80) != 0); SetFlag(OverflowFlag, overflow);
            WriteEaOnce(mode, register, 1, value, address);
            cycles = mode == 0 ? 6 : 8 + EffectiveAddressCycles(mode, register, 1);
            return true;
        }

        var isTst = operation == 0x4A00;
        var validEa = IsDataAlterable(mode, register)
            || (Is68020 && isTst && (mode == 1 && size != 1 || mode == 7 && register <= 4));
        if (size == 0 || !validEa) { cycles = 0; return false; }
        var isClr = operation == 0x4200;
        var isNeg = operation == 0x4400;
        var isNegx = operation == 0x4000;
        var isNot = operation == 0x4600;
        if (!isClr && !isNeg && !isNegx && !isNot && !isTst) { cycles = 0; return false; }

        var previousZero = (_sr & ZeroFlag) != 0;
        var exceptionCyclesAtEntry = _exceptionCycles;
        uint eaAddress = uint.MaxValue;
        var operand = Is68020 && isTst && mode == 7 && register is 2 or 3
            ? ReadEffectiveAddress(mode, register, size)
            : ReadEaOnce(mode, register, size, out eaAddress);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = (size == 4 ? 0 : 4) + EffectiveAddressCycles(mode, register, size);
            return true;
        }
        uint result;
        if (isClr) result = 0;
        else if (isNeg) result = Subtract(0, operand, 0, size, true);
        else if (isNegx) result = Subtract(0, operand, (_sr & ExtendFlag) != 0 ? 1u : 0u, size, true);
        else if (isNot) result = ~operand & SizeMask(size);
        else result = operand;

        if (isClr || isNot || isTst) SetLogicFlags(result, size);
        if (isNegx)
        {
            SetFlag(ZeroFlag, previousZero && result == 0);
        }
        if (!isTst) WriteEaOnce(mode, register, size, result, eaAddress);
        cycles = mode == 0
            ? isTst || size != 4 ? 4 : 6
            : (isTst ? 4 : size == 4 ? 12 : 8) + EffectiveAddressCycles(mode, register, size);
        return true;
    }

    private bool TryExecuteCompareMemory(ushort opcode, out int cycles)
    {
        if ((opcode & 0xF138) != 0xB108 || ((opcode >> 6) & 3) == 3)
        {
            cycles = 0;
            return false;
        }

        var size = 1 << ((opcode >> 6) & 3);
        var sourceReg = opcode & 7;
        var destinationReg = (opcode >> 9) & 7;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var sourceAddressBefore = _dataAddress[8 + sourceReg];
        var sourceAddress = DecodeEffectiveAddress(3, sourceReg, size);
        var source = size switch { 1 => ReadByte(sourceAddress), 2 => ReadWord(sourceAddress), _ => ReadLong(sourceAddress) };
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            if (size == 4) _dataAddress[8 + sourceReg] = unchecked(sourceAddressBefore + 2);
            if (size == 4 && sourceReg == 7) SyncStackPointer();
            cycles = 8;
            return true;
        }
        var destinationAddressBefore = _dataAddress[8 + destinationReg];
        var destinationAddress = DecodeEffectiveAddress(3, destinationReg, size);
        var destination = size switch { 1 => ReadByte(destinationAddress), 2 => ReadWord(destinationAddress), _ => ReadLong(destinationAddress) };
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            _dataAddress[8 + destinationReg] = destinationAddressBefore;
            if (destinationReg == 7) SyncStackPointer();
            cycles = size == 4 ? 16 : 12;
            return true;
        }
        _ = Subtract(destination, source, 0, size, false);
        cycles = size == 4 ? 20 : 12;
        return true;
    }

    private bool TryExecuteMultiplyDivide(ushort opcode, out int cycles)
    {
        var top = opcode >> 12;
        if (top is not (8 or 12) || ((opcode >> 6) & 3) != 3)
        {
            cycles = 0;
            return false;
        }

        var eaMode = (opcode >> 3) & 7;
        var eaRegister = opcode & 7;
        if (!IsDataSource(eaMode, eaRegister)) { cycles = 0; return false; }
        var exceptionCyclesAtEntry = _exceptionCycles;
        var source = (ushort)ReadEffectiveAddress(eaMode, eaRegister, 2);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = 8 + EffectiveAddressCycles(eaMode, eaRegister, 2) - 4;
            return true;
        }
        var destinationReg = (opcode >> 9) & 7;
        if (top == 12)
        {
            var signed = (opcode & 0x0100) != 0;
            var result = signed
                ? (uint)((int)(short)_dataAddress[destinationReg] * (short)source)
                : (uint)((ushort)_dataAddress[destinationReg] * source);
            _dataAddress[destinationReg] = result;
            SetLogicFlags(result, 4);
            var work = (uint)(signed ? (ushort)(source ^ (source << 1)) : source);
            cycles = (Is68020 ? 28 : 38 + 2 * System.Numerics.BitOperations.PopCount(work)) + EffectiveAddressCycles(eaMode, eaRegister, 2);
            return true;
        }

        var signedDivision = (opcode & 0x0100) != 0;
        if (source == 0)
        {
            RaiseException(5);
            cycles = 38 + EffectiveAddressCycles(eaMode, eaRegister, 2);
            return true;
        }

        var dividendValue = _dataAddress[destinationReg];
        if (!signedDivision)
        {
            var dividend = dividendValue;
            var quotient = dividend / source;
            var remainder = dividend % source;
            if (quotient > ushort.MaxValue)
            {
                SetFlag(NegativeFlag, true);
                SetFlag(ZeroFlag, quotient == 0);
                SetFlag(OverflowFlag, true); SetFlag(CarryFlag, false);
            }
            else
            {
                _dataAddress[destinationReg] = remainder << 16 | quotient;
                SetLogicFlags(quotient, 2);
            }
        }
        else
        {
            var dividend = (int)dividendValue;
            var divisor = (short)source;
            var quotient = (long)dividend / divisor;
            var remainder = dividend % divisor;
            if (quotient is < short.MinValue or > short.MaxValue)
            {
                SetFlag(NegativeFlag, true);
                SetFlag(ZeroFlag, quotient == 0);
                SetFlag(OverflowFlag, true); SetFlag(CarryFlag, false);
            }
            else
            {
                _dataAddress[destinationReg] = ((uint)(ushort)(short)remainder << 16) | (ushort)(short)quotient;
                SetLogicFlags((uint)quotient, 2);
            }
        }
        cycles = (Is68020
            ? (signedDivision ? 56 : 44)
            : (signedDivision
                ? DivideSignedCycles((int)dividendValue, (short)source)
                : DivideUnsignedCycles(dividendValue, source)))
            + EffectiveAddressCycles(eaMode, eaRegister, 2);
        return true;
    }

    private static int DivideUnsignedCycles(uint dividend, ushort divisor)
    {
        if ((dividend >> 16) >= divisor) return 10;
        var microcycles = 38;
        var shiftedDivisor = (uint)divisor << 16;
        for (var bit = 0; bit < 15; bit++)
        {
            var carry = (dividend & 0x8000_0000) != 0;
            dividend = unchecked(dividend << 1);
            if (carry) dividend = unchecked(dividend - shiftedDivisor);
            else
            {
                microcycles += 2;
                if (dividend >= shiftedDivisor)
                {
                    dividend -= shiftedDivisor;
                    microcycles--;
                }
            }
        }
        return microcycles * 2;
    }

    private static int DivideSignedCycles(int dividend, short divisor)
    {
        var microcycles = 6 + (dividend < 0 ? 1 : 0);
        var absoluteDividend = (ulong)Math.Abs((long)dividend);
        var absoluteDivisor = (ushort)Math.Abs((int)divisor);
        if ((absoluteDividend >> 16) >= absoluteDivisor) return (microcycles + 2) * 2;

        var absoluteQuotient = (uint)(absoluteDividend / absoluteDivisor);
        microcycles += 55;
        if (divisor >= 0) microcycles += dividend >= 0 ? -1 : 1;
        for (var bit = 0; bit < 15; bit++)
        {
            if ((absoluteQuotient & 0x0000_8000) == 0) microcycles++;
            absoluteQuotient <<= 1;
        }
        return microcycles * 2;
    }

    internal uint ReadEaOnce(int mode, int register, int size, out uint address)
    {
        if (mode == 0) { address = uint.MaxValue; return _dataAddress[register] & SizeMask(size); }
        if (mode == 1) { address = uint.MaxValue; return _dataAddress[8 + register] & SizeMask(size); }
        if (mode == 7 && register == 4)
        {
            address = uint.MaxValue;
            return size switch { 1 => (uint)(FetchExtensionWord() & 0xFF), 2 => FetchExtensionWord(), 4 => FetchExtensionLong(), _ => 0u };
        }
        var oldAddressRegister = mode == 3 && size == 4 ? _dataAddress[8 + register] : 0;
        var exceptionCyclesAtEntry = _exceptionCycles;
        address = DecodeEffectiveAddress(mode, register, size);
        var value = size switch { 1 => ReadByte(address), 2 => ReadWord(address), _ => mode == 4 ? ReadLongPreDecrement(address) : ReadLong(address) };
        if (_exceptionCycles != exceptionCyclesAtEntry && mode == 3 && size == 4)
        {
            _dataAddress[8 + register] = oldAddressRegister;
            if (register == 7) SyncStackPointer();
        }
        return value;
    }

    internal void WriteEaOnce(int mode, int register, int size, uint value, uint address)
    {
        if (mode == 0) { _dataAddress[register] = (_dataAddress[register] & ~SizeMask(size)) | (value & SizeMask(size)); return; }
        if (mode == 1) { _dataAddress[8 + register] = value; return; }
        switch (size)
        {
            case 1: WriteByte(address, (byte)value); break;
            case 2: WriteWord(address, (ushort)value); break;
            case 4 when mode == 4: WriteLongPreDecrement(address, value); break;
            default: WriteLong(address, value); break;
        }
    }

    internal static bool IsDataAlterable(int mode, int register) => mode is 0 or 2 or 3 or 4 or 5 or 6 || (mode == 7 && register <= 1);
    internal static bool IsDataSource(int mode, int register) => mode != 1 && (mode is >= 0 and <= 6 || (mode == 7 && register <= 4));

    private static byte BcdSub(byte destination, byte source, int extend, out bool borrow, out bool overflow)
    {
        var low = (destination & 0x0F) - (source & 0x0F) - extend;
        var binary = (ushort)(destination - source - extend);
        var result = (ushort)(binary - ((low & 0x10) != 0 ? 6 : 0));
        if ((binary & 0x100) != 0) result = (ushort)(result - 0x60);
        borrow = (result & 0x300) != 0;
        overflow = (result & 0x80) == 0 && (binary & 0x80) != 0;
        return (byte)result;
    }
}
