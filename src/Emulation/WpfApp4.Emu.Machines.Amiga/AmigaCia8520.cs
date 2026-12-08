namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCia8520Snapshot(byte Pra, byte Prb, byte Ddra, byte Ddrb,
    ushort TimerALatch, ushort TimerBLatch, ushort TimerA, ushort TimerB, uint Tod, uint Alarm,
    uint TodReadLatch, bool TodLatched, byte Shift, byte IcrFlags, byte IcrMask, byte Cra, byte Crb, byte InputA, byte InputB);

/// <summary>Amiga CIA8520 register/timer core. Timer ticks are supplied at E-clock rate.</summary>
public sealed class AmigaCia8520
{
    private byte _pra, _prb, _ddra, _ddrb, _shift, _icrFlags, _icrMask, _cra, _crb;
    private uint _tod, _alarm, _todReadLatch;
    private ushort _timerALatch = 0xFFFF, _timerBLatch = 0xFFFF, _timerA = 0xFFFF, _timerB = 0xFFFF;
    private byte _inputA = 0xFF, _inputB = 0xFF;
    private bool _todLatched;
    private bool _irq;

    public Action<bool>? IrqChanged { get; set; }
    /// <summary>The serial port left output mode: how the computer acknowledges a key.</summary>
    public Action? SerialOutputEnded { get; set; }
    public byte EffectivePortA => (byte)((_pra & _ddra) | (_inputA & ~_ddra));
    public byte PortAOutput => _pra;
    public byte DataDirectionA => _ddra;
    public bool OverlayEnabled => (EffectivePortA & 1) != 0;
    public bool IrqAsserted => (_icrFlags & _icrMask & 0x1F) != 0;

    public byte ReadRegister(int register)
    {
        byte value = (register & 0xF) switch
        {
            0 => EffectivePortA, 1 => (byte)((_prb & _ddrb) | (_inputB & ~_ddrb)), 2 => _ddra, 3 => _ddrb,
            4 => (byte)_timerA, 5 => (byte)(_timerA >> 8), 6 => (byte)_timerB, 7 => (byte)(_timerB >> 8),
            8 => ReadTodLow(), 9 => (byte)((_todLatched ? _todReadLatch : _tod) >> 8), 10 => ReadTodHigh(),
            12 => _shift,
            13 => ReadIcr(), 14 => _cra, 15 => _crb, _ => 0xFF
        };
        return value;
    }

    public void WriteRegister(int register, byte value)
    {
        switch (register & 0xF)
        {
            case 0: _pra = value; break; case 1: _prb = value; break; case 2: _ddra = value; break; case 3: _ddrb = value; break;
            case 4: _timerALatch = (ushort)((_timerALatch & 0xFF00) | value); break;
            case 5: _timerALatch = (ushort)((_timerALatch & 0x00FF) | (value << 8)); if ((_cra & 1) == 0) _timerA = _timerALatch; break;
            case 6: _timerBLatch = (ushort)((_timerBLatch & 0xFF00) | value); break;
            case 7: _timerBLatch = (ushort)((_timerBLatch & 0x00FF) | (value << 8)); if ((_crb & 1) == 0) _timerB = _timerBLatch; break;
            case 8: SetTodByte(0, value); break;
            case 9: SetTodByte(8, value); break;
            case 10: SetTodByte(16, value); break;
            case 12: _shift = value; break;
            case 13: if ((value & 0x80) != 0) _icrMask |= (byte)(value & 0x1F); else _icrMask &= (byte)~value; UpdateIrq(); break;
            case 14: if ((_cra & ~value & 0x40) != 0) SerialOutputEnded?.Invoke(); _cra = (byte)(value & 0xEF); if ((value & 0x10) != 0) _timerA = _timerALatch; break;
            case 15: _crb = (byte)(value & 0xEF); if ((value & 0x10) != 0) _timerB = _timerBLatch; break;
        }
    }

    public void AdvanceEClock(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            bool timerAUnderflow = (_cra & 0x21) == 1 && DecrementTimerA();
            if ((_crb & 0x61) == 1) DecrementTimerB();
            else if (timerAUnderflow && (_crb & 0x60) is 0x40 or 0x60) DecrementTimerB();
        }
    }

    public void ClockCnt()
    {
        bool timerAUnderflow = (_cra & 0x21) == 0x21 && DecrementTimerA();
        if ((_crb & 0x61) == 0x21 || (timerAUnderflow && (_crb & 0x60) is 0x40 or 0x60)) DecrementTimerB();
    }
    public void ClockTod()
    {
        _tod = (_tod + 1) & 0x00FF_FFFF;
        if (_tod == _alarm) { _icrFlags |= 4; UpdateIrq(); }
    }
    /// <summary>A byte clocked in by the device on the serial port.</summary>
    public void ReceiveSerial(byte value) { _shift = value; _icrFlags |= 8; UpdateIrq(); }
    public void SetInputs(byte portA, byte portB) { _inputA = portA; _inputB = portB; }
    public AmigaCia8520Snapshot Capture() => new(_pra, _prb, _ddra, _ddrb, _timerALatch, _timerBLatch, _timerA, _timerB,
        _tod, _alarm, _todReadLatch, _todLatched, _shift, _icrFlags, _icrMask, _cra, _crb, _inputA, _inputB);
    public void Restore(AmigaCia8520Snapshot s)
    {
        _pra=s.Pra; _prb=s.Prb; _ddra=s.Ddra; _ddrb=s.Ddrb; _timerALatch=s.TimerALatch; _timerBLatch=s.TimerBLatch;
        _timerA=s.TimerA; _timerB=s.TimerB; _tod=s.Tod; _alarm=s.Alarm; _shift=s.Shift; _icrFlags=s.IcrFlags;
        _todReadLatch=s.TodReadLatch; _todLatched=s.TodLatched; _icrMask=s.IcrMask; _cra=s.Cra; _crb=s.Crb;
        _inputA=s.InputA; _inputB=s.InputB; UpdateIrq();
    }
    public void Reset()
    {
        _pra=_prb=_ddra=_ddrb=_shift=_icrFlags=_icrMask=_cra=_crb=0; _tod=_alarm=_todReadLatch=0;
        _timerALatch=_timerBLatch=_timerA=_timerB=0xFFFF; _inputA=_inputB=0xFF; _todLatched=false; UpdateIrq();
    }
    private byte ReadIcr()
    {
        byte result = (byte)(_icrFlags | (IrqAsserted ? 0x80 : 0));
        _icrFlags = 0; UpdateIrq(); return result;
    }
    private void Underflow(ref ushort timer, ushort latch, ref byte control, byte flag)
    {
        _icrFlags |= flag; timer = latch; if ((control & 8) != 0) control &= 0xFE; UpdateIrq();
    }
    private bool DecrementTimerA()
    {
        if (--_timerA != 0xFFFF) return false;
        Underflow(ref _timerA, _timerALatch, ref _cra, 1);
        return true;
    }
    private void DecrementTimerB()
    {
        if (--_timerB == 0xFFFF) Underflow(ref _timerB, _timerBLatch, ref _crb, 2);
    }
    private void UpdateIrq()
    {
        bool irq = IrqAsserted;
        if (irq == _irq) return;
        _irq = irq; IrqChanged?.Invoke(irq);
    }
    private byte ReadTodLow()
    {
        byte value = (byte)(_todLatched ? _todReadLatch : _tod);
        _todLatched = false;
        return value;
    }
    private byte ReadTodHigh()
    {
        _todReadLatch = _tod; _todLatched = true;
        return (byte)(_tod >> 16);
    }
    private void SetTodByte(int shift, byte value)
    {
        ref uint target = ref ((_crb & 0x80) != 0 ? ref _alarm : ref _tod);
        uint mask = 0xFFu << shift;
        target = (target & ~mask) | ((uint)value << shift);
    }
}
