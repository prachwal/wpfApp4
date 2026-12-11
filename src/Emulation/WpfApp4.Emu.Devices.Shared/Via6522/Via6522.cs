using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Via6522;

public sealed class Via6522 : IMemoryMapped
{
    private byte _orb, _ora, _ddrb, _ddra, _sr, _acr, _pcr, _ifr, _ier;
    private ushort _t1Latch, _t2Latch, _t1Counter, _t2Counter;
    private long _t1Remaining, _t2Remaining;
    private long _ca2PulseCycles, _cb2PulseCycles;
    private int _shiftCount;
    private bool _shiftActive;
    private int _shiftDelay; // Advance cycles until the next half-bit step of an internally clocked shift (0: none pending; not saved)
    private bool _t1Running, _t2Running, _t1Pb7, _t1InterruptArmed, _t2InterruptArmed;
    private bool _t2ShiftMode; // ACR selects a shift mode clocked by T2 (cached so that Advance tests one field)
    private byte _latchedPortA, _latchedPortB;
    private bool _ca1, _ca2, _cb1, _cb2, _cb1Output;
    private byte _portBInput;

    public string Name => "VIA 6522";
    public byte PortAInput { get; set; }
    public byte PortBInput
    {
        get => _portBInput;
        set
        {
            var pb6Falling = (_portBInput & 0x40) != 0 && (value & 0x40) == 0;
            _portBInput = value;
            if (pb6Falling && (_acr & 0x20) != 0 && (_ddrb & 0x40) == 0 && _t2Running) DecrementT2PulseCounter();
        }
    }
    public event Action<bool>? Ca2OutputChanged;
    public event Action<bool>? Cb2OutputChanged;
    public event Action<bool>? Cb1OutputChanged;
    public event Action<byte>? PortAOutputChanged;
    public event Action<byte>? PortBOutputChanged;
    public byte PortAOutput => _ora;
    public byte PortADirection => _ddra;
    public byte PortBDirection => _ddrb;
    public bool Cb2OutputEnabled => (_acr & 0x1C) switch
    {
        0x00 => ((_pcr >> 5) & 0x07) >= 4,
        0x10 or 0x14 or 0x18 or 0x1C => true,
        _ => false
    };
    public bool Ca2 => _ca2;
    public bool Cb2 => _cb2;
    public byte PortBOutput => (_acr & 0x80) != 0
        ? (byte)((_orb & _ddrb & 0x7F) | (_t1Pb7 ? 0x80 : 0))
        : (byte)(_orb & _ddrb);
    public bool Irq => (_ifr & _ier & 0x7F) != 0;

    public byte Read(uint offset) => (offset & 0x0F) switch
    {
        0 => ReadPortB(), 1 => ReadPortA(true), 15 => ReadPortA(false), 2 => _ddrb, 3 => _ddra,
        4 => ReadT1Low(), 5 => (byte)(_t1Counter >> 8), 6 => (byte)_t1Latch, 7 => (byte)(_t1Latch >> 8),
        8 => ReadT2Low(), 9 => (byte)(_t2Counter >> 8), 10 => ReadShiftRegister(), 11 => _acr, 12 => _pcr,
        13 => (byte)(_ifr | (Irq ? 0x80 : 0)), 14 => (byte)(_ier | 0x80), _ => 0xFF
    };

    /// <summary>Odczyt rejestru bez skutków ubocznych (bez kasowania flag IFR, bez uruchamiania SR i handshake'u): do podglądu w UI.</summary>
    public byte Peek(uint offset) => (offset & 0x0F) switch
    {
        0 =>
            PeekPortB(),
        1 or 15 => (byte)((_ora & _ddra) | (((_acr & 0x01) != 0 ? _latchedPortA : PortAInput) & ~_ddra)),
        4 => (byte)_t1Counter,
        8 => (byte)_t2Counter,
        10 => _sr,
        _ => Read(offset)
    };

    private byte PeekPortB()
    {
        var input = (_acr & 0x02) != 0 ? _latchedPortB : PortBInput;
        var value = (byte)((_orb & _ddrb) | (input & ~_ddrb));
        return (_acr & 0x80) != 0 ? (byte)((value & 0x7F) | (_t1Pb7 ? 0x80 : 0)) : value;
    }

    public void Write(uint offset, byte value)
    {
        switch (offset & 0x0F)
        {
            case 0:
            {
                var previousOutput = PortBOutput;
                _orb = value;
                ClearPortBInterrupts();
                TriggerCb2Handshake();
                NotifyPortBOutputChanged(previousOutput);
                break;
            }
            case 1:
            case 15:
            {
                _ora = value;
                if ((offset & 0x0F) == 1) { ClearPortAInterrupts(); TriggerCa2Handshake(); }
                NotifyPortAOutputChanged();
                break;
            }
            case 2:
            {
                var previousOutput = PortBOutput;
                _ddrb = value;
                NotifyPortBOutputChanged(previousOutput);
                break;
            }
            case 3:
            {
                _ddra = value;
                NotifyPortAOutputChanged();
                break;
            }
            case 4: _t1Latch = (ushort)((_t1Latch & 0xFF00) | value); break;
            case 5:
            {
                var previousOutput = PortBOutput;
                _t1Latch = (ushort)((_t1Latch & 0x00FF) | (value << 8));
                _t1Counter = _t1Latch;
                _t1Remaining = (long)_t1Latch + 3; // the Advance of the write cycle itself follows, so the first read shows the latch
                _t1Running = _t1InterruptArmed = true;
                _t1Pb7 = false;
                _ifr &= 0xBF;
                NotifyPortBOutputChanged(previousOutput);
                break;
            }
            case 6: _t1Latch = (ushort)((_t1Latch & 0xFF00) | value); break;
            case 7: _t1Latch = (ushort)((_t1Latch & 0x00FF) | (value << 8)); _ifr &= 0xBF; break;
            case 8: _t2Latch = (ushort)((_t2Latch & 0xFF00) | value); break;
            case 9: _t2Latch = (ushort)((_t2Latch & 0x00FF) | (value << 8)); _t2Counter = _t2Latch; _t2Remaining = ShiftClockedByT2() ? (_t2Latch & 0xFF) + 3L : (long)_t2Latch + 3; _t2Running = _t2InterruptArmed = true; _ifr &= 0xDF; break;
            case 10:
                _sr = value;
                _ifr &= 0xFB;
                StartShift();
                break;
            case 11:
            {
                var previousPortBOutput = PortBOutput;
                if ((value & 0x80) != 0 && (_acr & 0x80) == 0) _t1Pb7 = true; // enabling the T1 output puts PB7 high (VICE, MAME)
                if (_t2Running && ((_acr ^ value) & 0x20) != 0)
                {
                    // The switch between timer and pulse-counting mode acts one cycle late: stopping T2 still counts the write
                    // cycle, starting it does not (VICE viacore.c "stopping decrements one further tick" / t2_startup_delay;
                    // viavarious via9). The Advance of the write cycle itself follows this call with the new ACR.
                    if ((value & 0x20) != 0) AdvanceT2(1);
                    else _t2Remaining = (long)_t2Counter + 3;
                }
                else if (!_t2Running && ((value | _acr) & 0x20) == 0 && IsT2ShiftMode(value))
                {
                    // T2 was never written: it free-runs from power-on in the hardware, so a shift mode that needs it starts it from zero.
                    _t2Running = true;
                    _t2Remaining = (_t2Counter & 0xFF) + 2L;
                }
                else if (_t2Running && ((value | _acr) & 0x20) == 0 && IsT2ShiftMode(value) != IsT2ShiftMode(_acr))
                {
                    // T2 is an 8-bit timer while the shift register is clocked by it: the low byte reloads from its latch and the
                    // high byte only counts the low-byte underflows (VICE viacore.c, ACR write "restart_t2_alarms").
                    _t2Remaining = IsT2ShiftMode(value) ? (_t2Counter & 0xFF) + 2L : (long)_t2Counter + 2;
                }
                ChangeShiftMode(_acr, value);
                _acr = value;
                _t2ShiftMode = IsT2ShiftMode(value);
                NotifyPortBOutputChanged(previousPortBOutput);
                if ((_acr & 0x1C) == 0) ApplyControl2Output(_pcr, 5, SetCb2Output);
                break;
            }
            case 12:
                _pcr = value;
                _ca2PulseCycles = _cb2PulseCycles = 0;
                ApplyControl2Output(_pcr, 1, SetCa2Output);
                if ((_acr & 0x1C) == 0) ApplyControl2Output(_pcr, 5, SetCb2Output);
                break;
            case 13: _ifr &= (byte)~(value & 0x7F); break;
            case 14: if ((value & 0x80) != 0) _ier |= (byte)(value & 0x7F); else _ier &= (byte)~(value & 0x7F); break;
        }
    }

    // perf-reviewed 2026-12-11: the timer fast paths (AdvanceT1, AdvanceT2) hold only a compare and a store; expiry, pulse and shift work sit in
    // separate non-inlined methods so that Advance stays small. Measured Release: 300M Advance(1) with T1 free-run and T2 running 1800 ms (before the
    // 2026-12-11 timer rework) -> 1230 ms -> 1290 ms with the shift register engine; VIC-20 with the real KERNAL, 20M cycles, best of 7: 4167-4222 ms
    // before the shift engine, 4213-4276 ms after (within run variance). The idle-VIA micro loop (303 -> 610 ms) is the JIT no longer inlining Advance into the
    // loop, not extra work.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if ((_ca2PulseCycles | _cb2PulseCycles) != 0) AdvancePulses(cycles);
        if (_t1Running) AdvanceT1(cycles);
        if (_t2Running && (_acr & 0x20) == 0) AdvanceT2(cycles);
        if (_shiftActive) AdvanceShift(cycles);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AdvancePulses(long cycles)
    {
        if (_ca2PulseCycles > 0 && cycles > 0 && (_ca2PulseCycles -= Math.Min(cycles, _ca2PulseCycles)) == 0) SetCa2Output(true);
        if (_cb2PulseCycles > 0 && cycles > 0 && (_cb2PulseCycles -= Math.Min(cycles, _cb2PulseCycles)) == 0) SetCb2Output(true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AdvanceShift(long cycles)
    {
        if ((_acr & 0x1C) is 0x08 or 0x18) AdvancePhi2Shift(cycles);
    }

    public Via6522State CaptureState() => new(Via6522State.CurrentVersion, _orb, _ora, _ddrb, _ddra, _sr, _acr, _pcr, _ifr, _ier,
        _t1Latch, _t2Latch, _t1Counter, _t2Counter, _t1Remaining, _t2Remaining, _ca2PulseCycles, _cb2PulseCycles,
        _shiftCount, _shiftActive, _t1Running, _t2Running, _t1Pb7, _t1InterruptArmed, _t2InterruptArmed,
        _latchedPortA, _latchedPortB, _ca1, _ca2, _cb1, _cb2, _cb1Output, PortAInput, _portBInput);

    public void RestoreState(Via6522State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != Via6522State.CurrentVersion || state.ShiftCount is < 0 or > 8
            || state.Ca2PulseCycles < 0 || state.Cb2PulseCycles < 0)
            throw new ArgumentException("Nieprawidlowy stan VIA 6522.", nameof(state));
        _orb = state.Orb; _ora = state.Ora; _ddrb = state.Ddrb; _ddra = state.Ddra;
        _sr = state.Sr; _acr = state.Acr; _pcr = state.Pcr; _ifr = state.Ifr; _ier = state.Ier; _t2ShiftMode = IsT2ShiftMode(state.Acr);
        _t1Latch = state.T1Latch; _t2Latch = state.T2Latch; _t1Counter = state.T1Counter; _t2Counter = state.T2Counter;
        _t1Remaining = state.T1Remaining; _t2Remaining = state.T2Remaining;
        _ca2PulseCycles = state.Ca2PulseCycles; _cb2PulseCycles = state.Cb2PulseCycles;
        _shiftCount = state.ShiftCount; _shiftActive = state.ShiftActive;
        _t1Running = state.T1Running; _t2Running = state.T2Running; _t1Pb7 = state.T1Pb7;
        _t1InterruptArmed = state.T1InterruptArmed; _t2InterruptArmed = state.T2InterruptArmed;
        _latchedPortA = state.LatchedPortA; _latchedPortB = state.LatchedPortB;
        _ca1 = state.Ca1; _ca2 = state.Ca2; _cb1 = state.Cb1; _cb2 = state.Cb2; _cb1Output = state.Cb1Output;
        PortAInput = state.PortAInput; _portBInput = state.PortBInput;
        Ca2OutputChanged?.Invoke(_ca2); Cb2OutputChanged?.Invoke(_cb2); Cb1OutputChanged?.Invoke(_cb1Output);
        PortAOutputChanged?.Invoke(PortAOutput);
        PortBOutputChanged?.Invoke(PortBOutput);
    }

    public void SetCa1(bool level)
    {
        if (_ca1 != level && level == ((_pcr & 0x01) != 0))
        {
            _ifr |= 0x02;
            if ((_acr & 0x01) != 0) _latchedPortA = PortAInput;
            if (((_pcr >> 1) & 0x07) == 4) SetCa2Output(true);
        }
        _ca1 = level;
    }

    public void SetCb1(bool level)
    {
        var changed = _cb1 != level;
        var shiftMode = _acr & 0x1C;
        if (changed && level == ((_pcr & 0x10) != 0))
        {
            _ifr |= 0x10;
            if ((_acr & 0x02) != 0) _latchedPortB = PortBInput;
            if (shiftMode == 0 && ((_pcr >> 5) & 0x07) == 4) SetCb2Output(true);
        }
        _cb1 = level;
        if (changed && level && (shiftMode is 0x0C or 0x1C) && _shiftActive)
            ClockShiftRegister(_acr & 0x1C);
    }

    public void SetCa2(bool level)
    {
        var mode = (_pcr >> 1) & 0x07;
        if (mode >= 4) return;
        if (_ca2 != level && level == (mode is 2 or 3)) _ifr |= 0x01;
        _ca2 = level;
    }

    public void SetCb2(bool level)
    {
        var shiftMode = _acr & 0x1C;
        if (shiftMode is 0x04 or 0x08 or 0x0C)
        {
            _cb2 = level;
            return;
        }
        if (shiftMode is 0x10 or 0x14 or 0x18 or 0x1C) return;
        var mode = (_pcr >> 5) & 0x07;
        if (mode >= 4) return;
        if (_cb2 != level && level == (mode is 2 or 3)) _ifr |= 0x08;
        _cb2 = level;
    }

    /// <summary>
    /// A low RES clears the port, control and interrupt registers but not the timers (counters and latches) or the shift register
    /// (Rockwell datasheet; VICE viacore_reset, MAME device_reset). The control lines float high, the T1 output on PB7 idles high,
    /// and the CA1/CB1 inputs keep the level their devices drive.
    /// </summary>
    public void Reset()
    {
        var portBChanged = PortBOutput != 0;
        var ca2WasLow = !_ca2 && ((_pcr >> 1) & 0x07) >= 4;
        var shiftMode = _acr & 0x1C;
        var cb2IsOutput = shiftMode is 0x10 or 0x14 or 0x18 or 0x1C
            || (shiftMode == 0 && ((_pcr >> 5) & 0x07) >= 4);
        var cb2WasLow = !_cb2 && cb2IsOutput;
        var cb1Changed = _cb1Output;
        _orb = _ora = _ddrb = _ddra = _acr = _pcr = _ifr = _ier = 0;
        _t2ShiftMode = false;
        _t1Pb7 = true;
        _t1InterruptArmed = _t2InterruptArmed = false;
        _shiftCount = _shiftDelay = 0;
        _shiftActive = false;
        _ca2PulseCycles = _cb2PulseCycles = 0;
        _latchedPortA = _latchedPortB = 0;
        _ca2 = _cb2 = true;
        _cb1Output = false;
        if (portBChanged) PortBOutputChanged?.Invoke(0);
        NotifyPortAOutputChanged();
        if (ca2WasLow) Ca2OutputChanged?.Invoke(true);
        if (cb2WasLow) Cb2OutputChanged?.Invoke(true);
        if (cb1Changed) Cb1OutputChanged?.Invoke(false);
    }

    private byte ReadPortA(bool handshake)
    {
        if (handshake) ClearPortAInterrupts();
        var input = (_acr & 0x01) != 0 ? _latchedPortA : PortAInput;
        if (handshake) TriggerCa2Handshake();
        return (byte)((_ora & _ddra) | (input & ~_ddra));
    }

    private byte ReadPortB()
    {
        ClearPortBInterrupts();
        var input = (_acr & 0x02) != 0 ? _latchedPortB : PortBInput;
        var value = (byte)((_orb & _ddrb) | (input & ~_ddrb));
        return (_acr & 0x80) != 0 ? (byte)((value & 0x7F) | (_t1Pb7 ? 0x80 : 0)) : value;
    }

    private static void ApplyControl2Output(byte control, int shift, Action<bool> setOutput)
    {
        var mode = (control >> shift) & 0x07;
        if (mode >= 4) setOutput(mode is 4 or 5 or 7);
    }

    private void ClearPortAInterrupts()
        => _ifr &= IsCa2InterruptIndependent(_pcr) ? (byte)0xFD : (byte)0xFC;

    private void ClearPortBInterrupts()
        => _ifr &= IsCb2InterruptIndependent(_pcr) ? (byte)0xEF : (byte)0xE7;

    private static bool IsCa2InterruptIndependent(byte pcr) => (pcr & 0x0E) is 0x02 or 0x06;
    private static bool IsCb2InterruptIndependent(byte pcr) => (pcr & 0xE0) is 0x20 or 0x60;

    private void TriggerCa2Handshake()
    {
        var mode = (_pcr >> 1) & 0x07;
        if (mode is not (4 or 5)) return;
        SetCa2Output(false);
        if (mode == 5) _ca2PulseCycles = 1;
    }

    private void TriggerCb2Handshake()
    {
        if ((_acr & 0x1C) != 0) return;
        var mode = (_pcr >> 5) & 0x07;
        if (mode is not (4 or 5)) return;
        SetCb2Output(false);
        if (mode == 5) _cb2PulseCycles = 1;
    }

    private void SetCa2Output(bool level)
    {
        if (_ca2 == level) return;
        _ca2 = level;
        Ca2OutputChanged?.Invoke(level);
    }

    private void SetCb2Output(bool level)
    {
        if (_cb2 == level) return;
        _cb2 = level;
        Cb2OutputChanged?.Invoke(level);
    }

    private byte ReadT1Low() { _ifr &= 0xBF; return (byte)_t1Counter; }
    private byte ReadT2Low() { _ifr &= 0xDF; return (byte)_t2Counter; }
    private byte ReadShiftRegister()
    {
        _ifr &= 0xFB;
        StartShift();
        return _sr;
    }

    // A read or write of SR starts a byte when none is running (VICE viacore.c setup_shifting). Internally clocked modes make two
    // half-steps per bit (CB1 low + shift out, CB1 high + shift in): T2 modes take one step per low-byte underflow, phi2 modes one
    // per cycle, so a phi2 byte takes 16 cycles. Free-running output never stops. The external-clock modes count bits instead.
    private void StartShift()
    {
        var mode = _acr & 0x1C;
        if (mode == 0 || _shiftActive) return;
        _shiftActive = true;
        _shiftCount = 0;
        if (mode is 0x08 or 0x18) _shiftDelay = 2; // the first step is the next cycle, after this cycle's Advance
    }

    private void ChangeShiftMode(byte oldAcr, byte newAcr)
    {
        var oldMode = oldAcr & 0x1C;
        var newMode = newAcr & 0x1C;
        if (newMode == 0) _ifr &= 0xFB; // disabled: the SR flag is held at 0 (VICE; Rockwell)
        if ((oldMode is 0x0C or 0x1C) != (newMode is 0x0C or 0x1C)) { _shiftActive = false; _shiftCount = 0; }
        if (newMode is not (0x08 or 0x18)) { if (oldMode is 0x08 or 0x18) _shiftDelay = 0; }
        else if (oldMode is not (0x08 or 0x18) && _shiftActive) _shiftDelay = 4; // VICE: first phi2 step 3 cycles after the ACR write
    }

    private void SetCb1Output(bool level)
    {
        if (_cb1Output == level) return;
        _cb1Output = level;
        Cb1OutputChanged?.Invoke(level);
    }

    // One half-bit step of an internally clocked shift (VICE do_shiftregister). Shift out rotates SR left and puts the old bit 7 on
    // CB2; shift in moves CB2 into bit 0 of the left-shifting SR (VICE `SR << 1 | cb2_in`, MAME shift_in).
    private void ShiftStep(int mode)
    {
        if (!_shiftActive) return;
        var shiftOut = (mode & 0x10) != 0;
        if ((_shiftCount & 1) == 0)
        {
            SetCb1Output(false);
            if (shiftOut)
            {
                var bit = (_sr & 0x80) != 0;
                _sr = (byte)((_sr << 1) | (bit ? 1 : 0));
                SetCb2Output(bit);
            }
        }
        else
        {
            SetCb1Output(true);
            if (!shiftOut) _sr = (byte)((_sr << 1) | (_cb2 ? 1 : 0));
        }

        if (++_shiftCount < 16) return;
        _shiftCount = 0;
        if (mode == 0x10) return; // free-running output has no byte counter and sets no flag
        _ifr |= 0x04;
        _shiftActive = false;
    }

    private void ShiftSteps(int mode, long count)
    {
        // Whole turns of the free-running output leave SR and the lines as they were: skip them unless a listener hears CB2.
        if (mode == 0x10 && count > 48 && Cb2OutputChanged is null && Cb1OutputChanged is null) count -= (count - 32) / 16 * 16;
        for (; count > 0 && _shiftActive; count--) ShiftStep(mode);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AdvancePhi2Shift(long cycles)
    {
        var mode = _acr & 0x1C;
        if (_shiftDelay <= 0) _shiftDelay = 1;
        if (_shiftDelay > cycles) { _shiftDelay -= (int)cycles; return; }
        var steps = cycles - _shiftDelay + 1;
        _shiftDelay = 1;
        ShiftSteps(mode, steps);
        if (!_shiftActive) _shiftDelay = 0;
    }

    private void AdvanceT1(long cycles)
    {
        // _t1Remaining counts the cycles until the counter wraps from $FFFF to the latch; the counter reads _t1Remaining - 2,
        // so a read after a T1C-H write at cycle w shows the latch at w+1, 0 at w+1+latch and $FFFF at w+2+latch, where the flag
        // is set (VICE viacore.c t1zero / t1reload, MAME 6522via.cpp; VICE testprogs VIC20/viavarious via1, via4, via9).
        // The counter reloads in one-shot mode too (VICE: "always reload from latch, contrary to datasheet"); only the
        // interrupt and the PB7 edge happen once per write of T1C-H.
        var u = _t1Remaining - cycles;
        if (u > 1)
        {
            _t1Remaining = u;
            _t1Counter = unchecked((ushort)(u - 2));
            return;
        }

        ExpireT1(u);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ExpireT1(long u)
    {
        var period = (long)_t1Latch + 2;
        // The flag event is the cycle that ends with _t1Remaining == 1 (mod period); a start value of 1 is the event already seen.
        var expiries = (1 - u) / period + (_t1Remaining == 1 ? 0 : 1);
        if (expiries > 0 && _t1InterruptArmed)
        {
            // After a one-shot expiry no interrupt comes until T1C-H is written again, even if ACR is switched to free-run
            // meanwhile (VICE: the zero alarm is only re-armed by a T1C-H write; MAME: t1_active). via3 sub tests b, d.
            _ifr |= 0x40;
            if ((_acr & 0x40) != 0)
            {
                if ((_acr & 0x80) != 0 && (expiries & 1) != 0) SetT1Pb7(!_t1Pb7);
            }
            else
            {
                _t1InterruptArmed = false;
                if ((_acr & 0x80) != 0) SetT1Pb7(!_t1Pb7);
            }
        }

        _t1Remaining = ((u - 1) % period + period) % period + 1;
        _t1Counter = unchecked((ushort)(_t1Remaining - 2));
    }

    private void SetT1Pb7(bool level)
    {
        if (_t1Pb7 == level) return;
        var previousOutput = PortBOutput;
        _t1Pb7 = level;
        NotifyPortBOutputChanged(previousOutput);
    }

    private void NotifyPortBOutputChanged(byte previousOutput)
    {
        var output = PortBOutput;
        if (output != previousOutput) PortBOutputChanged?.Invoke(output);
    }

    private void NotifyPortAOutputChanged() => PortAOutputChanged?.Invoke(PortAOutput);

    private void AdvanceT2(long cycles)
    {
        if (ShiftClockedByT2())
        {
            AdvanceT2EightBit(cycles);
            return;
        }

        {
            // Same phase as T1: _t2Remaining == 1 is the $FFFF read where the flag is set; after that T2 keeps counting down as
            // a 16-bit counter ($FFFF, $FFFE, ...; VICE, MAME).
            var u = _t2Remaining - cycles;
            if (u > 1)
            {
                _t2Remaining = u;
                _t2Counter = unchecked((ushort)(u - 2));
                return;
            }

            ExpireT2(u);
        }
    }

    // T2 as an 8-bit timer (ACR shift mode 001, 100 or 101) while no shift is running: the low byte counts latch .. 0, $FF and
    // reloads from the low latch; each low-byte underflow decrements the high byte, and the flag is set once per write of T2C-H
    // when the high byte wraps from 0 to $FF. So T2 does raise its interrupt in shift mode, later than the low period alone.
    // Reference: VICE viacore_t2_zero_alarm / viacore_t2_underflow_alarm; VICE testprogs viavarious via20, via21.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AdvanceT2EightBit(long cycles)
    {
        var mode = _acr & 0x1C;
        if (_shiftDelay > 0)
        {
            // A step is pending from an earlier underflow (it follows the underflow by two cycles).
            if (_shiftDelay <= cycles) { _shiftDelay = 0; ShiftStep(mode); }
            else _shiftDelay -= (int)cycles;
        }

        var u = _t2Remaining - cycles;
        var hi = (byte)(_t2Counter >> 8);
        if (u > 1)
        {
            _t2Remaining = u;
            _t2Counter = (ushort)(hi << 8 | (byte)(u - 2));
            return;
        }

        var period = (_t2Latch & 0xFF) + 2L;
        var underflows = (1 - u) / period + (_t2Remaining == 1 ? 0 : 1);
        if (underflows > hi && _t2InterruptArmed)
        {
            _ifr |= 0x20;
            _t2InterruptArmed = false;
        }

        if (_shiftActive && underflows > 0 && mode is 0x04 or 0x10 or 0x14)
        {
            var first = _t2Remaining > 1 ? _t2Remaining - 1 : period;           // Advance index of the first underflow
            var due = cycles - 2 >= first ? Math.Min(underflows, (cycles - 2 - first) / period + 1) : 0;
            if (due < underflows) _shiftDelay = (int)(first + (underflows - 1) * period + 2 - cycles);
            ShiftSteps(mode, due);
        }

        hi = unchecked((byte)(hi - underflows));
        _t2Remaining = ((u - 1) % period + period) % period + 1;
        _t2Counter = (ushort)(hi << 8 | (byte)(_t2Remaining - 2));
    }

    private static bool IsT2ShiftMode(byte acr) => (acr & 0x1C) is 0x04 or 0x10 or 0x14;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ExpireT2(long u)
    {
        if (_t2Remaining > 1 && _t2InterruptArmed)
        {
            _ifr |= 0x20;
            _t2InterruptArmed = false;
        }
        _t2Remaining = ((u - 1) % 65_536 + 65_536) % 65_536 + 1;
        _t2Counter = unchecked((ushort)(_t2Remaining - 2));
    }

    private bool ShiftClockedByT2() => _t2ShiftMode;

    private void DecrementT2PulseCounter()
    {
        if (_t2Counter == 0)
        {
            _t2Counter = 0xFFFF;
            if (_t2InterruptArmed)
            {
                _ifr |= 0x20;
                _t2InterruptArmed = false;
            }
        }
        else _t2Counter--;
    }

    // One bit of an externally clocked shift (CB1 rising edge): shift in takes CB2 into bit 0 of the left-shifting SR, shift out
    // rotates SR left and puts the old bit 7 on CB2.
    private void ClockShiftRegister(int mode)
    {
        if (mode == 0x0C) _sr = (byte)((_sr << 1) | (_cb2 ? 1 : 0));
        else
        {
            var bit = (_sr & 0x80) != 0;
            _sr = (byte)((_sr << 1) | (bit ? 1 : 0));
            SetCb2Output(bit);
        }

        if (++_shiftCount == 8)
        {
            _ifr |= 0x04;
            _shiftActive = false;
        }
    }
}
