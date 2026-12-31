using System.Numerics;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>Width-independent 386 integer arithmetic; undefined flags are preserved deterministically.</summary>
public sealed partial class Cpu80386
{
    private const uint CarryFlag = 1, ParityFlag = 4, AuxiliaryFlag = 0x10, ZeroFlag = 0x40, SignFlag = 0x80, OverflowFlag = 0x800;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Flag(uint flag) => flag switch
    {
        CarryFlag => State.GetCarryFlag(),
        ZeroFlag => State.GetZeroFlag(),
        SignFlag => State.GetSignFlag(),
        OverflowFlag => State.GetOverflowFlag(),
        ParityFlag => State.GetParityFlag(),
        AuxiliaryFlag => State.GetAuxiliaryFlag(),
        _ => (State.SystemEflags & flag) != 0
    };

    private void SetFlag(uint flag, bool value) => State.RawEflags = value ? State.RawEflags | flag : State.RawEflags & ~flag;

    private void SetResultFlags(uint result, int width)
    {
        var flags = State.RawEflags & ~(SignFlag | ZeroFlag | ParityFlag);
        if ((result & (1u << (width - 1))) != 0) flags |= SignFlag;
        if (result == 0) flags |= ZeroFlag;
        if ((BitOperations.PopCount(result & 0xFF) & 1) == 0) flags |= ParityFlag;
        State.RawEflags = flags;
    }

    // PRM ADD/ADC/SUB/SBB/CMP, AND/OR/XOR/TEST and Appendix C. No 286 silicon quirks are copied.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint Alu(int operation, uint left, uint right, int width)
    {
        var mask = WidthMask(width);
        left &= mask;
        right &= mask;
        var shift = (byte)(32 - width);
        uint result;
        switch (operation)
        {
            case 0: // ADD
                result = unchecked(left + right) & mask;
                State.SetLazyAdd(left, right, result, shift);
                return result;
            case 1: // OR
                result = left | right;
                State.SetLazyLogic(result, shift);
                return result;
            case 2: // ADC
            {
                var carry = State.GetCarryFlag() ? 1u : 0u;
                result = unchecked(left + right + carry) & mask;
                if (carry == 0) State.SetLazyAdd(left, right, result, shift);
                else State.SetLazyAdc1(left, right, result, shift);
                return result;
            }
            case 3: // SBB
            {
                var carry = State.GetCarryFlag() ? 1u : 0u;
                result = unchecked(left - right - carry) & mask;
                if (carry == 0) State.SetLazySub(left, right, result, shift);
                else State.SetLazySbb1(left, right, result, shift);
                return result;
            }
            case 4: // AND
                result = left & right;
                State.SetLazyLogic(result, shift);
                return result;
            case 6: // XOR
                result = left ^ right;
                State.SetLazyLogic(result, shift);
                return result;
            default: // SUB (5) or CMP (7)
                result = unchecked(left - right) & mask;
                State.SetLazySub(left, right, result, shift);
                return result;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint Increment(uint value, int width, bool decrement)
    {
        var mask = WidthMask(width);
        value &= mask;
        var result = (decrement ? unchecked(value - 1) : unchecked(value + 1)) & mask;
        State.SetLazyIncDec(value, result, (byte)(32 - width), decrement ? LazyFlagOp.Dec : LazyFlagOp.Inc);
        return result;
    }

    // PRM MUL/IMUL: the implicit product occupies AX, DX:AX or EDX:EAX; only CF/OF are defined.
    private void Multiply(uint source, int width, bool signed)
    {
        var accumulator = ReadRegister(0, width);
        var product = signed ? unchecked((ulong)(Signed(accumulator, width) * Signed(source, width))) : (ulong)accumulator * source;
        var low = (uint)product & WidthMask(width);
        var high = (uint)(product >> width) & WidthMask(width);
        var overflow = signed ? unchecked((long)product) != Signed(low, width) : high != 0;
        if (width == 8) State.AX = (ushort)product;
        else { WriteRegister(0, width, low); WriteRegister(2, width, high); }
        SetFlag(CarryFlag, overflow);
        SetFlag(OverflowFlag, overflow);
    }

    // PRM DIV/IDIV: validate the quotient before touching any destination or flag.
    private void Divide(uint source, int width, bool signed)
    {
        var dividend = width == 8 ? State.AX : ((ulong)ReadRegister(2, width) << width) | ReadRegister(0, width);
        if (source == 0) throw new Cpu80386FaultException(0, "Dzielenie przez zero.");
        ulong quotient;
        ulong remainder;
        if (signed)
        {
            var signedDividend = width == 8 ? (short)dividend : width == 16 ? (int)dividend : unchecked((long)dividend);
            var divisor = Signed(source, width);
            if (signedDividend == long.MinValue && divisor == -1) throw new Cpu80386FaultException(0, "Przepełnienie ilorazu IDIV.");
            var result = signedDividend / divisor;
            var minimum = -(1L << (width - 1));
            var maximum = (1L << (width - 1)) - 1;
            if (result < minimum || result > maximum) throw new Cpu80386FaultException(0, "Przepełnienie ilorazu IDIV.");
            quotient = unchecked((ulong)result);
            remainder = unchecked((ulong)(signedDividend % divisor));
        }
        else
        {
            quotient = dividend / source;
            remainder = dividend % source;
            if (quotient > WidthMask(width)) throw new Cpu80386FaultException(0, "Przepełnienie ilorazu DIV.");
        }
        if (width == 8) { State.AL = (byte)quotient; State.AH = (byte)remainder; }
        else { WriteRegister(0, width, (uint)quotient); WriteRegister(2, width, (uint)remainder); }
    }

    // PRM RCL/RCR/ROL/ROR and SAL/SAR/SHL/SHR: 386 masks every count to five bits.
    private uint Shift(int operation, uint value, int width, int count)
    {
        count &= 31;
        if (count == 0) return value;
        var result = ComputeShift(operation, value, width, count, State.RawEflags, out var flags);
        State.RawEflags = flags;
        return result;
    }

    private static uint ComputeShift(int operation, uint value, int width, int count, uint flags, out uint updatedFlags)
    {
        var mask = WidthMask(width);
        var sign = 1u << (width - 1);
        var carry = (flags & CarryFlag) != 0;
        uint result;
        switch (operation)
        {
            case 0: // ROL
            {
                var rot = count & (width - 1);
                result = rot == 0 ? value : ((value << rot) | (value >> (width - rot))) & mask;
                carry = (result & 1) != 0;
                break;
            }
            case 1: // ROR
            {
                var rot = count & (width - 1);
                result = rot == 0 ? value : ((value >> rot) | (value << (width - rot))) & mask;
                carry = (result & sign) != 0;
                break;
            }
            case 4: // SHL/SAL
            {
                if (count < width)
                {
                    carry = ((value >> (width - count)) & 1) != 0;
                    result = (value << count) & mask;
                }
                else
                {
                    carry = count == width && (value & 1) != 0;
                    result = 0;
                }
                break;
            }
            case 5: // SHR
            {
                if (count < width)
                {
                    carry = ((value >> (count - 1)) & 1) != 0;
                    result = value >> count;
                }
                else
                {
                    carry = count == width && (value & sign) != 0;
                    result = 0;
                }
                break;
            }
            case 7: // SAR
            {
                if (count < width)
                {
                    carry = ((value >> (count - 1)) & 1) != 0;
                    result = width == 32 ? (uint)((int)value >> count)
                        : width == 16 ? (uint)((short)value >> count) & 0xFFFFu
                        : (uint)((sbyte)value >> count) & 0xFFu;
                }
                else
                {
                    var negative = (value & sign) != 0;
                    carry = negative;
                    result = negative ? mask : 0u;
                }
                break;
            }
            default: // RCL (2), RCR (3)
            {
                result = value;
                for (var i = 0; i < count; i++)
                {
                    if (operation == 2)
                    {
                        var high = (result & sign) != 0;
                        result = ((result << 1) | (carry ? 1u : 0)) & mask;
                        carry = high;
                    }
                    else
                    {
                        var low = (result & 1) != 0;
                        result = (result >> 1) | (carry ? sign : 0);
                        carry = low;
                    }
                }
                break;
            }
        }
        flags = carry ? flags | CarryFlag : flags & ~CarryFlag;
        if (operation is 4 or 5 or 7)
        {
            flags &= ~(SignFlag | ZeroFlag | ParityFlag);
            if ((result & sign) != 0) flags |= SignFlag;
            if (result == 0) flags |= ZeroFlag;
            if ((BitOperations.PopCount(result & 0xFF) & 1) == 0) flags |= ParityFlag;
        }
        if (count == 1)
        {
            var resultHigh = (result & sign) != 0;
            var overflow = operation switch
            {
                0 or 2 or 4 => resultHigh ^ carry,
                1 or 3 => resultHigh ^ ((result & (sign >> 1)) != 0),
                5 => (value & sign) != 0,
                _ => false
            };
            flags = overflow ? flags | OverflowFlag : flags & ~OverflowFlag;
        }
        updatedFlags = flags;
        return result;
    }
}
