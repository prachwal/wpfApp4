using System.Numerics;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>Width-independent 386 integer arithmetic; undefined flags are preserved deterministically.</summary>
public sealed partial class Cpu80386
{
    private const uint CarryFlag = 1, ParityFlag = 4, AuxiliaryFlag = 0x10, ZeroFlag = 0x40, SignFlag = 0x80, OverflowFlag = 0x800;
    private bool Flag(uint flag) => (State.RawEflags & flag) != 0;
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
    private uint Alu(int operation, uint left, uint right, int width)
    {
        var mask = WidthMask(width);
        var sign = 1u << (width - 1);
        uint result;
        var flags = State.RawEflags;
        if (operation is 1 or 4 or 6)
        {
            result = operation == 1 ? left | right : operation == 4 ? left & right : left ^ right;
            flags &= ~(CarryFlag | OverflowFlag);
            // AF is undefined for logical operations, so it is preserved.
        }
        else
        {
            var carry = (operation is 2 or 3) && (flags & CarryFlag) != 0 ? 1u : 0u;
            bool cf, of;
            if (operation is 0 or 2)
            {
                var raw = (ulong)left + right + carry;
                result = (uint)(raw & mask);
                cf = raw > mask;
                of = (~(left ^ right) & (left ^ result) & sign) != 0;
            }
            else
            {
                result = unchecked(left - right - carry) & mask;
                cf = (ulong)left < (ulong)right + carry;
                of = ((left ^ right) & (left ^ result) & sign) != 0;
            }
            flags &= ~(CarryFlag | OverflowFlag | AuxiliaryFlag);
            if (cf) flags |= CarryFlag;
            if (of) flags |= OverflowFlag;
            if (((left ^ right ^ result) & 0x10) != 0) flags |= AuxiliaryFlag;
        }
        result &= mask;
        flags &= ~(SignFlag | ZeroFlag | ParityFlag);
        if ((result & sign) != 0) flags |= SignFlag;
        if (result == 0) flags |= ZeroFlag;
        if ((BitOperations.PopCount(result & 0xFF) & 1) == 0) flags |= ParityFlag;
        State.RawEflags = flags;
        return result;
    }

    private uint Increment(uint value, int width, bool decrement)
    {
        var mask = WidthMask(width);
        var sign = 1u << (width - 1);
        var result = (decrement ? unchecked(value - 1) : unchecked(value + 1)) & mask;
        var flags = State.RawEflags & ~(OverflowFlag | AuxiliaryFlag | SignFlag | ZeroFlag | ParityFlag);
        if ((decrement ? value : result) == sign) flags |= OverflowFlag;
        if (((value ^ 1 ^ result) & 0x10) != 0) flags |= AuxiliaryFlag;
        if ((result & sign) != 0) flags |= SignFlag;
        if (result == 0) flags |= ZeroFlag;
        if ((BitOperations.PopCount(result & 0xFF) & 1) == 0) flags |= ParityFlag;
        State.RawEflags = flags;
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
        var mask = WidthMask(width);
        var sign = 1u << (width - 1);
        var flags = State.RawEflags;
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
        State.RawEflags = flags;
        return result;
    }
}
