using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pia;

public sealed class Pia6820 : IMemoryMapped
{
    private byte _ddra, _ddrb, _ora, _orb, _cra, _crb;
    private bool _ca1, _ca2, _cb1, _cb2, _ca1Flag, _ca2Flag, _cb1Flag, _cb2Flag;
    private bool _cb2OutputRose;
    private long _ca2PulseCycles, _cb2PulseCycles;

    public string Name => "PIA 6820";
    public byte PortAInput { get; set; }
    public byte PortBInput { get; set; }
    public byte PortBPins => (byte)((_orb & _ddrb) | (PortBInput & ~_ddrb));
    public event Action<byte>? PortAOutput;
    public event Action<byte>? PortBOutput;
    public event Action<bool>? Ca2OutputChanged;
    public event Action<bool>? Cb2OutputChanged;
    public bool Ca2 => _ca2;
    public bool Cb2 => _cb2;
    public bool Ca2OutputEnabled => (_cra & 0x20) != 0;
    public bool Cb2OutputEnabled => (_crb & 0x20) != 0;
    public bool IrqA => (_ca1Flag && (_cra & 0x01) != 0) || (_ca2Flag && (_cra & 0x28) == 0x08);
    public bool IrqB => (_cb1Flag && (_crb & 0x01) != 0) || (_cb2Flag && (_crb & 0x28) == 0x08);

    public byte Read(uint offset) => offset switch
    {
        0 => ReadPortA(), 1 => (byte)((_cra & 0x3F) | (_ca2Flag ? 0x40 : 0) | (_ca1Flag ? 0x80 : 0)),
        2 => ReadPortB(), 3 => (byte)((_crb & 0x3F) | (_cb2Flag ? 0x40 : 0) | (_cb1Flag ? 0x80 : 0)), _ => 0xFF
    };

    /// <summary>Odczyt rejestru bez skutków ubocznych (bez kasowania flag i handshake'u CA2/CB2): do podglądu w UI.</summary>
    public byte Peek(uint offset) => offset switch
    {
        0 => (_cra & 0x04) == 0 ? _ddra : (byte)((_ora & _ddra) | (PortAInput & ~_ddra)),
        2 => (_crb & 0x04) == 0 ? _ddrb : PortBPins,
        _ => Read(offset)
    };

    public void Write(uint offset, byte value)
    {
        switch (offset)
        {
            case 0 when (_cra & 0x04) == 0: _ddra = value; PortAOutput?.Invoke((byte)(_ora & _ddra)); break;
            case 0: _ora = value; PortAOutput?.Invoke((byte)(_ora & _ddra)); break;
            case 1:
                var ca2WasOutputLow = (_cra & 0x38) == 0x30;
                _cra = (byte)(value & 0x3F);
                _ca2PulseCycles = 0;
                if (IsControl2Output(_cra))
                    _ca2Flag = false;
                else if (ca2WasOutputLow && (_cra & 0x30) == 0x10)
                    _ca2Flag = true;
                ApplyControl2Output(_cra, SetCa2Output);
                break;
            case 2 when (_crb & 0x04) == 0: _ddrb = value; PortBOutput?.Invoke((byte)(_orb & _ddrb)); break;
            case 2: _orb = value; PortBOutput?.Invoke((byte)(_orb & _ddrb)); TriggerCb2Handshake(); break;
            case 3:
                var cb2WasOutput = IsControl2Output(_crb);
                _crb = (byte)(value & 0x3F);
                _cb2PulseCycles = 0;
                if (IsControl2Output(_crb))
                    _cb2Flag = false;
                else if (cb2WasOutput && _cb2OutputRose)
                {
                    _cb2Flag = true;
                    _cb2OutputRose = false;
                }
                ApplyControl2Output(_crb, SetCb2Output);
                break;
        }
    }

    public void SetCa1(bool level)
    {
        if (_ca1 != level && level == ((_cra & 0x02) != 0))
        {
            _ca1Flag = true;
            if (IsControl2Automatic(_cra)) SetCa2Output(true);
        }
        _ca1 = level;
    }

    public void SetCb1(bool level)
    {
        if (_cb1 != level && level == ((_crb & 0x02) != 0))
        {
            _cb1Flag = true;
            if (IsControl2Automatic(_crb)) SetCb2Output(true);
        }
        _cb1 = level;
    }

    public void SetCa2(bool level)
    {
        if ((_cra & 0x20) != 0) return;
        if (_ca2 != level && level == ((_cra & 0x10) != 0)) _ca2Flag = true;
        _ca2 = level;
    }

    public void SetCb2(bool level)
    {
        if ((_crb & 0x20) != 0) return;
        if (_cb2 != level && level == ((_crb & 0x10) != 0)) _cb2Flag = true;
        _cb2 = level;
    }

    public void Reset()
    {
        var portAChanged = (_ora & _ddra) != 0;
        var portBChanged = (_orb & _ddrb) != 0;
        var ca2Changed = _ca2 && (_cra & 0x20) != 0;
        var cb2Changed = _cb2 && (_crb & 0x20) != 0;
        _ddra = _ddrb = _ora = _orb = _cra = _crb = 0;
        _ca1 = _ca2 = _cb1 = _cb2 = _ca1Flag = _ca2Flag = _cb1Flag = _cb2Flag = _cb2OutputRose = false;
        _ca2PulseCycles = _cb2PulseCycles = 0;
        if (portAChanged) PortAOutput?.Invoke(0);
        if (portBChanged) PortBOutput?.Invoke(0);
        if (ca2Changed) Ca2OutputChanged?.Invoke(false);
        if (cb2Changed) Cb2OutputChanged?.Invoke(false);
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (_ca2PulseCycles > 0 && cycles > 0 && (_ca2PulseCycles -= Math.Min(cycles, _ca2PulseCycles)) == 0) SetCa2Output(true);
        if (_cb2PulseCycles > 0 && cycles > 0 && (_cb2PulseCycles -= Math.Min(cycles, _cb2PulseCycles)) == 0) SetCb2Output(true);
    }

    private byte ReadPortA()
    {
        if ((_cra & 0x04) == 0) return _ddra;
        _ca1Flag = false;
        if ((_cra & 0x20) == 0) _ca2Flag = false;
        TriggerCa2Handshake();
        return (byte)((_ora & _ddra) | (PortAInput & ~_ddra));
    }

    private byte ReadPortB()
    {
        if ((_crb & 0x04) == 0) return _ddrb;
        _cb1Flag = false;
        if ((_crb & 0x20) == 0) _cb2Flag = false;
        return PortBPins;
    }

    private static bool IsControl2Output(byte control) => (control & 0x20) != 0;
    private static bool IsControl2Manual(byte control) => (control & 0x10) != 0;
    private static bool IsControl2Pulse(byte control) => (control & 0x08) != 0;
    private static bool IsControl2Automatic(byte control) => IsControl2Output(control) && !IsControl2Manual(control) && !IsControl2Pulse(control);

    private static void ApplyControl2Output(byte control, Action<bool> setOutput)
    {
        if (IsControl2Output(control)) setOutput(IsControl2Manual(control) ? (control & 0x08) != 0 : true);
    }

    private void TriggerCa2Handshake()
    {
        if (!IsControl2Output(_cra) || IsControl2Manual(_cra)) return;
        SetCa2Output(false);
        if (IsControl2Pulse(_cra)) _ca2PulseCycles = 1;
    }

    private void TriggerCb2Handshake()
    {
        if (!IsControl2Output(_crb) || IsControl2Manual(_crb)) return;
        SetCb2Output(false);
        if (IsControl2Pulse(_crb)) _cb2PulseCycles = 1;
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
        if (level) _cb2OutputRose = true;
        else _cb2OutputRose = false;
        _cb2 = level;
        Cb2OutputChanged?.Invoke(level);
    }

    public Pia6820StateSnapshot CaptureState() => new(
        _ddra, _ddrb, _ora, _orb, _cra, _crb,
        _ca1, _ca2, _cb1, _cb2, _ca1Flag, _ca2Flag, _cb1Flag, _cb2Flag,
        _cb2OutputRose, _ca2PulseCycles, _cb2PulseCycles, PortAInput, PortBInput);

    public void RestoreState(Pia6820StateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _ddra = state.Ddra;
        _ddrb = state.Ddrb;
        _ora = state.Ora;
        _orb = state.Orb;
        _cra = state.Cra;
        _crb = state.Crb;
        _ca1 = state.Ca1;
        _ca2 = state.Ca2;
        _cb1 = state.Cb1;
        _cb2 = state.Cb2;
        _ca1Flag = state.Ca1Flag;
        _ca2Flag = state.Ca2Flag;
        _cb1Flag = state.Cb1Flag;
        _cb2Flag = state.Cb2Flag;
        _cb2OutputRose = state.Cb2OutputRose;
        _ca2PulseCycles = state.Ca2PulseCycles;
        _cb2PulseCycles = state.Cb2PulseCycles;
        PortAInput = state.PortAInput;
        PortBInput = state.PortBInput;
    }
}

public sealed record Pia6820StateSnapshot(
    byte Ddra,
    byte Ddrb,
    byte Ora,
    byte Orb,
    byte Cra,
    byte Crb,
    bool Ca1,
    bool Ca2,
    bool Cb1,
    bool Cb2,
    bool Ca1Flag,
    bool Ca2Flag,
    bool Cb1Flag,
    bool Cb2Flag,
    bool Cb2OutputRose,
    long Ca2PulseCycles,
    long Cb2PulseCycles,
    byte PortAInput,
    byte PortBInput);
