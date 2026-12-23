using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>MUL/IMUL/DIV/IDIV and BCD-adjust instructions.</summary>
public sealed partial class Cpu8086
{
    // --- MUL/IMUL/DIV/IDIV — see docs/emulation/archive/tasks/E24-cpu-8086.md ---

    // perf-reviewed 2026-12-23: Release byte MUL/JMP, 100k steps, median of three best-of-five:
    // fast 12.57→10.16 ms, exact 48.59→46.55 ms; REP 12.86→10.57 / 49.12→47.32 ms, 0 B.
    private void Mul8(byte src)
    {
        int product = _state.AL * src;
        // REP leaves the internal sign latch set in the multiply microcode.
        if (_repPrefix != RepPrefix.None) product = -product;
        _state.AX = (ushort)product;
        _state.CF = _state.OF = _state.AH != 0;
        _state.ZF = false; // real Intel silicon always clears ZF here — see docs/emulation/archive/tasks/E24-cpu-8086.md
        // SF/AF/PF are spec-undefined — left untouched rather than fabricating a formula
    }

    private void Mul16(ushort src)
    {
        uint result = (uint)_state.AX * src;
        if (_repPrefix != RepPrefix.None) result = unchecked(0u - result);
        _state.AX = (ushort)result;
        _state.DX = (ushort)(result >> 16);
        _state.CF = _state.OF = _state.DX != 0;
        _state.ZF = false;
    }

    private void Imul8(byte srcByte)
    {
        sbyte src = (sbyte)srcByte;
        int product = (sbyte)_state.AL * src;
        // Same REP sign-inversion silicon quirk as IDIV: a REP prefix preceding IMUL negates the
        // product (see docs/emulation/archive/tasks/E24-cpu-8086.md; not exercised by the SingleStepTests
        // suite but documented there). CF/OF are computed from the inverted result.
        if (_repPrefix != RepPrefix.None) product = -product;
        _state.AX = (ushort)(short)product;
        _state.CF = _state.OF = _state.AH != ((_state.AL & 0x80) != 0 ? 0xFF : 0x00);
    }

    private void Imul16(ushort src)
    {
        int product = (short)_state.AX * (int)(short)src;
        if (_repPrefix != RepPrefix.None) product = -product;
        _state.AX = (ushort)product;
        _state.DX = (ushort)(product >> 16);
        _state.CF = _state.OF = product != (int)(short)_state.AX;
    }

    private void Div8(byte src)
    {
        int high = _state.AH;
        if (high >= src) { EarlyDivideFault(high, src, false); return; }
        int dividend = _state.AX;
        int quotient = dividend / src;
        _state.AH = (byte)(dividend % src);
        _state.AL = (byte)quotient;
    }

    private void Div16(ushort src)
    {
        if (_state.DX >= src) { EarlyDivideFault(_state.DX, src, true); return; }
        uint dividend = (uint)((_state.DX << 16) | _state.AX);
        uint quotient = dividend / src;
        _state.DX = (ushort)(dividend % src);
        _state.AX = (ushort)quotient;
    }

    private bool Idiv8(byte srcByte)
    {
        sbyte src = (sbyte)srcByte;
        short dividend = (short)_state.AX;
        int high = Math.Abs((int)dividend) >> 8;
        int divisor = Math.Abs((int)src);
        if (high >= divisor) { SetEarlyDivideFlags(high, divisor, false); return true; }
        int quotient = dividend / src;
        // Quotient is truncated toward zero, but the range check is on the MAGNITUDE — -128 has
        // magnitude 128 which exceeds the byte's 127, so it faults even though -128 is otherwise
        // representable (e.g. 15693 / -122 = -128.63 truncates to -128 and faults). Verified against
        // the SingleStepTests hardware suite (see the E24 implementation report).
        if (quotient > 127 || quotient < -127) { SetLateSignedDivideFlags((uint)Math.Abs((int)dividend), divisor, 8); return true; }
        // A REP prefix (any of F2/F3) preceding IDIV inverts the sign of the quotient — a real
        // 8086 silicon quirk captured by the SingleStepTests hardware suite (the overflow check
        // happens on the true quotient first, then the inversion — so -128 inverts to +128 and
        // faults). Verified against the E24 implementation report.
        if (_repPrefix != RepPrefix.None)
        {
            quotient = -quotient;
            if (quotient > 127 || quotient < -127) return true;
        }
        _state.AH = (byte)(sbyte)(dividend % src);
        _state.AL = (byte)(sbyte)quotient;
        return false;
    }

    private bool Idiv16(ushort srcWord)
    {
        short src = (short)srcWord;
        int dividend = (_state.DX << 16) | _state.AX; // bit pattern reinterpreted as signed 32-bit
        int high = (int)(Math.Abs((long)dividend) >> 16);
        int divisor = Math.Abs((int)src);
        if (high >= divisor) { SetEarlyDivideFlags(high, divisor, true); return true; }
        long quotient = (long)dividend / src; // avoid host overflow for int.MinValue / -1
        // Same magnitude-based range check as Idiv8 — -32768 has magnitude 32768 which exceeds the
        // word's 32767, so it faults.
        if (quotient > short.MaxValue || quotient < -short.MaxValue)
        {
            SetLateSignedDivideFlags((uint)Math.Abs((long)dividend), divisor, 16);
            return true;
        }
        if (_repPrefix != RepPrefix.None)
        {
            quotient = -quotient;
            if (quotient > short.MaxValue || quotient < -short.MaxValue) return true;
        }
        _state.DX = (ushort)(short)(dividend % src);
        _state.AX = (ushort)(short)quotient;
        return false;
    }

    private void EarlyDivideFault(int high, int divisor, bool word)
    {
        SetEarlyDivideFlags(high, divisor, word);
        ServiceFault(0);
    }

    private void SetEarlyDivideFlags(int high, int divisor, bool word)
    {
        // CORD first subtracts the divisor from the high half. If there is no borrow,
        // INT 0 saves the flags from that subtraction (after signed magnitude conversion).
        SetSubFlags(high, divisor, 0, high - divisor, word);
    }

    private void SetLateSignedDivideFlags(uint magnitude, int divisor, int width)
    {
        // CORD updates flags on trial subtraction unless the shifted remainder carries out.
        // Its final rotate supplies the quotient sign bit to CF before POSTIDIV faults.
        int mask = (1 << width) - 1;
        int remainder = (int)(magnitude >> width);
        int lastTrial = remainder;
        for (int bit = width - 1; bit >= 0; bit--)
        {
            int shifted = (remainder << 1) | (int)((magnitude >> bit) & 1);
            if (shifted <= mask) lastTrial = shifted;
            remainder = shifted >= divisor ? shifted - divisor : shifted;
        }
        SetSubFlags(lastTrial, divisor, 0, lastTrial - divisor, width == 16);
        _state.CF = false;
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
        _state.CF = false;
        if ((oldAl & 0x0F) > 9 || oldAf)
        {
            _state.AL = (byte)(oldAl + 6);
            _state.AF = true;
        }
        else
        {
            _state.AF = false;
        }

        // Real 8086 silicon differs from the Intel-SDM pseudocode when AF==1: the second
        // adjustment's threshold is 0x9F (not 0x99), and the +6 step does not itself set CF.
        // Verified against the SingleStepTests/8086 hardware suite (see the E24 implementation report);
        // matches MartyPC's 8088 implementation.
        if (oldAl > (oldAf ? 0x9F : 0x99) || oldCf)
        {
            _state.AL = (byte)(_state.AL + 0x60);
            _state.CF = true;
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
        _state.CF = false;
        if ((oldAl & 0x0F) > 9 || oldAf)
        {
            _state.AL = (byte)(oldAl - 6);
            _state.AF = true;
        }
        else
        {
            _state.AF = false;
        }

        // Same AF-dependent threshold as DAA (see above).
        if (oldAl > (oldAf ? 0x9F : 0x99) || oldCf)
        {
            _state.AL = (byte)(_state.AL - 0x60);
            _state.CF = true;
        }

        _state.SF = (_state.AL & 0x80) != 0;
        _state.ZF = _state.AL == 0;
        _state.PF = EvenParity(_state.AL);
    }

    private void Aaa()
    {
        bool adjust = (_state.AL & 0x0F) > 9 || _state.AF;
        if (adjust)
        {
            // Real silicon adjusts AH and AL independently (AH+1, AL=(AL+6)&0x0F) — adding 0x106 to
            // the whole of AX instead is wrong when AL+6 carries out of the low nibble (AL in 0xFA-0xFF).
            _state.AH = (byte)(_state.AH + 1);
            _state.AL = (byte)((_state.AL + 6) & 0x0F);
            _state.AF = true;
            _state.CF = true;
        }
        else
        {
            _state.AL = (byte)(_state.AL & 0x0F);
            _state.AF = false;
            _state.CF = false;
        }
        CompleteAsciiAdjustTiming(adjust);
    }

    private void Aas()
    {
        bool adjust = (_state.AL & 0x0F) > 9 || _state.AF;
        if (adjust)
        {
            // Same independent AH/AL adjustment as AAA (see above).
            _state.AH = (byte)(_state.AH - 1);
            _state.AL = (byte)((_state.AL - 6) & 0x0F);
            _state.AF = true;
            _state.CF = true;
        }
        else
        {
            _state.AL = (byte)(_state.AL & 0x0F);
            _state.AF = false;
            _state.CF = false;
        }
        CompleteAsciiAdjustTiming(adjust);
    }

    // perf-reviewed 2026-12-23: 8086 AAA/AAS/JMP, 100k steps, Release, 0 B.
    // Exact 25.3→27.3 ms for both; additional traced clocks model the microcode branches.
    private void CompleteAsciiAdjustTiming(bool adjusted)
    {
        if (!_exactTimingEnabled || _is8088) return;
        // The 8086 AAA/AAS microcode takes an additional clock on the no-adjust path.
        AdvancePrefetchCycles(adjusted ? 8 : 9);
        _exactStepCyclesFollowTrace = true;
    }

    // perf-reviewed 2026-12-22: AAM/JMP Release, 250k steps, median of three best-of-5:
    // fast 18.33→18.61 ms, exact 114.88→111.84 ms, 0 B.
    private void Aam(byte imm8)
    {
        // AAM uses the unsigned CORD divide loop. Each quotient bit set costs
        // a clock, and the final low bit selects a two-clock path.
        if (_exactTimingEnabled && _is8088)
        {
            int quotient = imm8 == 0 ? 0 : _state.AL / imm8;
            _extraCyclesThisStep += -6 + BitOperations.PopCount((uint)quotient) + 2 * (quotient & 1);
            // The EU can enter CORD while the immediate fetch finishes T4.
            if (imm8 != 0 && _stepTraceTState > 0 && _lastStepBusTrace[^1].Phase == 4)
                _extraCyclesThisStep--;
            // The fault's five word transfers are included in the measured AAM time.
            if (imm8 == 0) _extraCyclesThisStep -= 5 * 4;
        }
        if (imm8 == 0)
        {
            // The divide-error path saves the flags from the zero high-half subtraction.
            SetSubFlags(0, 0, 0, 0, false);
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
