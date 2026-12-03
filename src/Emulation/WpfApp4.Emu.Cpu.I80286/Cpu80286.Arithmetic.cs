using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>MUL/IMUL/DIV/IDIV and BCD-adjust instructions.</summary>
public sealed partial class Cpu80286
{
    // --- MUL/IMUL/DIV/IDIV — see docs/emulation/archive/tasks/E24-cpu-80286.md ---

    private void Mul8(byte src)
    {
        _state.AX = (ushort)(_state.AL * src);
        _state.CF = _state.OF = _state.AH != 0;
        _state.ZF = false; // real Intel silicon always clears ZF here — see docs/emulation/archive/tasks/E24-cpu-80286.md
        // SF/AF/PF are spec-undefined — left untouched rather than fabricating a formula
    }

    private void Mul16(ushort src)
    {
        uint result = (uint)_state.AX * src;
        _state.AX = (ushort)result;
        _state.DX = (ushort)(result >> 16);
        _state.CF = _state.OF = _state.DX != 0;
        _state.ZF = false;
    }

    private void Imul8(byte srcByte)
    {
        sbyte src = (sbyte)srcByte;
        int product = (sbyte)_state.AL * src;
        _state.AX = (ushort)(short)product;
        _state.CF = _state.OF = _state.AH != ((_state.AL & 0x80) != 0 ? 0xFF : 0x00);
    }

    private void Imul16(ushort src)
    {
        int product = (short)_state.AX * (int)(short)src;
        _state.AX = (ushort)product;
        _state.DX = (ushort)(product >> 16);
        _state.CF = _state.OF = product != (int)(short)_state.AX;
    }

    private void Div8(byte src)
    {
        if (src == 0) { ServiceFault(0); return; }
        int dividend = _state.AX;
        int quotient = dividend / src;
        if (quotient > 0xFF) { ServiceFault(0); return; }
        _state.AH = (byte)(dividend % src);
        _state.AL = (byte)quotient;
    }

    private void Div16(ushort src)
    {
        if (src == 0) { ServiceFault(0); return; }
        uint dividend = (uint)((_state.DX << 16) | _state.AX);
        uint quotient = dividend / src;
        if (quotient > 0xFFFF) { ServiceFault(0); return; }
        _state.DX = (ushort)(dividend % src);
        _state.AX = (ushort)quotient;
    }

    private void Idiv8(byte srcByte)
    {
        sbyte src = (sbyte)srcByte;
        if (src == 0) { ServiceFault(0); return; }
        short dividend = (short)_state.AX;
        int quotient = dividend / src;
        if (quotient > sbyte.MaxValue || quotient < sbyte.MinValue) { ServiceFault(0); return; }
        _state.AH = (byte)(sbyte)(dividend % src);
        _state.AL = (byte)(sbyte)quotient;
    }

    private void Idiv16(ushort srcWord)
    {
        short src = (short)srcWord;
        if (src == 0) { ServiceFault(0); return; }
        int dividend = (_state.DX << 16) | _state.AX; // bit pattern reinterpreted as signed 32-bit
        long quotient = (long)dividend / src; // avoid host overflow for int.MinValue / -1
        if (quotient > short.MaxValue || quotient < short.MinValue) { ServiceFault(0); return; }
        _state.DX = (ushort)(short)(dividend % src);
        _state.AX = (ushort)(short)quotient;
    }

    private static int UnsignedDivideCycles(uint highHalf, uint lowHalf, uint divisor, int width)
    {
        if (divisor == 0 || highHalf >= divisor) return 60;

        var quotient = ((ulong)highHalf << width) | lowHalf;
        quotient /= divisor;
        var remainder = highHalf;
        var highCarryCount = 0;
        var mask = (1u << width) - 1;
        for (var bit = width - 1; bit >= 0; bit--)
        {
            var partial = ((ulong)remainder << 1) | ((lowHalf >> bit) & 1);
            if (partial > mask) highCarryCount++;
            remainder = (uint)(partial >= divisor ? partial - divisor : partial);
        }

        var baseCycles = width == 8 ? 80 : 144;
        return baseCycles + BitOperations.PopCount((uint)quotient) - highCarryCount + 2 * (int)(quotient & 1);
    }

    private static int SignedDivideCycles(long dividend, long divisor, int width, bool repeatPrefix)
    {
        var dividendMagnitude = Math.Abs(dividend);
        var divisorMagnitude = Math.Abs(divisor);
        var overhead = (dividend < 0 ? 4 : 0) - (divisor < 0 ? 1 : 0) + (repeatPrefix ? 2 : 0);
        if (divisorMagnitude == 0 || (dividendMagnitude >> width) >= divisorMagnitude)
            return 70 + overhead;

        var quotient = dividendMagnitude / divisorMagnitude;
        var baseCycles = width == 8 ? 101 : 165;
        var cycles = baseCycles + BitOperations.PopCount((uint)quotient) + 2 * (int)(quotient & 1) + overhead;
        if (quotient >= (1L << (width - 1))) cycles += 40;
        return cycles;
    }

    // --- BCD-adjust instructions — see the E24 implementation report ---

    private void Daa()
    {
        byte oldAl = _state.AL;
        bool oldCf = _state.CF;
        bool oldAf = _state.AF;
        if ((oldAl & 0x0F) > 9 || oldAf)
        {
            _state.AL = (byte)(oldAl + 6);
            _state.AF = true;
        }
        else
        {
            _state.AF = false;
        }

        // The high-digit step compares the original AL against 0x99 regardless of AF (hardware-captured
        // SingleStepTests/80286 vectors; the AF=1 case reaches 0x99 via the +6 above), and only that
        // step sets CF — a carry out of the +6 adjustment is not reflected in CF.
        if (oldAl > 0x99 || oldCf)
        {
            _state.AL = (byte)(_state.AL + 0x60);
            _state.CF = true;
        }
        else
        {
            _state.CF = false;
        }

        _state.SF = (_state.AL & 0x80) != 0;
        _state.ZF = _state.AL == 0;
        _state.PF = EvenParity(_state.AL);
    }

    private void Das()
    {
        byte oldAl = _state.AL;
        bool oldCf = _state.CF;
        bool oldAf = _state.AF;
        bool cf;
        if ((oldAl & 0x0F) > 9 || oldAf)
        {
            // The 80286 propagates the borrow out of this subtraction into CF (hardware-captured
            // SingleStepTests/80286 vectors); DAA's +6 carry cannot produce an observable difference
            // because AL >= 0xFA also trips the 0x99 high-digit step below.
            cf = oldAl < 6;
            _state.AL = (byte)(oldAl - 6);
            _state.AF = true;
        }
        else
        {
            cf = false;
            _state.AF = false;
        }

        // Same 0x99 high-digit threshold as DAA (see above); it compares the original AL and the
        // original CF, then only sets CF — the borrow above is already reflected.
        if (oldAl > 0x99 || oldCf)
        {
            _state.AL = (byte)(_state.AL - 0x60);
            cf = true;
        }

        _state.CF = cf;
        _state.SF = (_state.AL & 0x80) != 0;
        _state.ZF = _state.AL == 0;
        _state.PF = EvenParity(_state.AL);
    }

    private void Aaa()
    {
        if ((_state.AL & 0x0F) > 9 || _state.AF)
        {
            // The 80286 adds 0x106 to the whole of AX, so a carry out of AL (AL in 0xFA-0xFF)
            // propagates into AH on top of the +1 (verified with SingleStepTests/80286 vectors).
            _state.AX = unchecked((ushort)(_state.AX + 0x106));
            _state.AF = true;
            _state.CF = true;
        }
        else
        {
            _state.AF = false;
            _state.CF = false;
        }

        _state.AL = (byte)(_state.AL & 0x0F);
    }

    private void Aas()
    {
        if ((_state.AL & 0x0F) > 9 || _state.AF)
        {
            // Same whole-AX 0x106 adjustment as AAA, subtracted (borrow from AL reaches AH).
            _state.AX = unchecked((ushort)(_state.AX - 0x106));
            _state.AF = true;
            _state.CF = true;
        }
        else
        {
            _state.AF = false;
            _state.CF = false;
        }

        _state.AL = (byte)(_state.AL & 0x0F);
    }

    private void Aam(byte imm8)
    {
        if (imm8 == 0)
        {
            // Hardware (SingleStepTests/80286 aam 0 vectors): the aborted divide leaves PF/ZF/SF as if
            // AL had been shifted right by one bit — PF = parity(AL >> 1), ZF = (AL >> 1) == 0, SF = 0.
            // CF/AF/OF are undefined and masked by the corpus.
            byte shifted = (byte)(_state.AL >> 1);
            _state.SF = false;
            _state.ZF = shifted == 0;
            _state.PF = EvenParity(shifted);
            ServiceFault(0);
            return;
        }
        byte temp = _state.AL;
        _state.AH = (byte)(temp / imm8);
        _state.AL = (byte)(temp % imm8);
        _state.SF = (_state.AL & 0x80) != 0;
        _state.ZF = _state.AL == 0;
        _state.PF = EvenParity(_state.AL);
    }

    private void Aad(byte imm8)
    {
        byte al = _state.AL, ah = _state.AH;
        _state.AL = (byte)(al + ah * imm8);
        _state.AH = 0;
        _state.SF = (_state.AL & 0x80) != 0;
        _state.ZF = _state.AL == 0;
        _state.PF = EvenParity(_state.AL);
    }
}
