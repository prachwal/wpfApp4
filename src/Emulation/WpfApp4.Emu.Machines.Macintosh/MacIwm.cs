namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacIwmSnapshot(byte Phases, byte Control, byte Mode, byte State, long DelayRemaining);

/// <summary>
/// Apple IWM state lines, mode and status registers. The 16 lines (CA0-CA2, LSTRB, ENABLE, drive select, Q6, Q7) are set by
/// accessing address <c>$DFE1FF + n*$200</c> (even n clears, odd n sets). Behaviour: MAME iwm.cpp (secondary source).
/// Q6/Q7 pick the register read: 00 data (or $FF while idle), 01 status (bit 7 drive sense, bit 5 enabled, bits 4-0 mode),
/// 10 write handshake ($BF idle), 11 $FF. Switching ENABLE off keeps the chip active for 8388608 clocks unless mode bit 2 is set.
/// No drive is attached yet: the sense line reads high, so a Plus ROM sees an empty bus. Data transfer is not modelled.
/// </summary>
public sealed class MacIwm
{
    public const long SwitchOffDelayCycles = 8_388_608;
    private const byte StateIdle = 0, StateActive = 1, StateDelay = 2;
    private byte _phases, _control, _mode, _state = StateIdle;
    private long _delayRemaining;

    public int Mode => _mode;
    public int Phases => _phases;
    public bool Enabled => _state == StateActive;
    public bool SecondDriveSelected => (_control & 0x20) != 0;
    /// <summary>Drive sense line returned in status bit 7; a future drive will drive this.</summary>
    public bool Sense { get; set; } = true;

    public byte Read(int line)
    {
        Control(line);
        return (_control & 0xC0) switch
        {
            0x00 => _state != StateIdle ? (byte)0x00 : (byte)0xFF,
            0x40 => (byte)((_state != StateIdle ? 0x20 : 0) | _mode | (Sense ? 0x80 : 0)),
            0x80 => 0xBF,
            _ => 0xFF,
        };
    }

    public void Write(int line, byte value)
    {
        Control(line);
        if ((_control & 0xC0) == 0xC0 && (line & 1) != 0 && _state == StateIdle) _mode = (byte)(value & 0x1F);
    }

    public void Advance(long cycles)
    {
        if (_state != StateDelay) return;
        _delayRemaining -= cycles;
        if (_delayRemaining <= 0) { _state = StateIdle; _delayRemaining = 0; }
    }

    public void Reset() { _phases = 0; _control = 0; _mode = 0; _state = StateIdle; _delayRemaining = 0; }
    public MacIwmSnapshot Capture() => new(_phases, _control, _mode, _state, _delayRemaining);

    public void Restore(MacIwmSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _phases = (byte)(s.Phases & 0x0F); _control = s.Control; _mode = (byte)(s.Mode & 0x1F);
        _state = s.State <= StateDelay ? s.State : StateIdle; _delayRemaining = _state == StateDelay ? Math.Max(1, s.DelayRemaining) : 0;
    }

    private void Control(int line)
    {
        line &= 15;
        int bit = 1 << (line >> 1);
        if (line < 8) { if ((line & 1) != 0) _phases |= (byte)bit; else _phases &= (byte)~bit; }
        else if ((line & 1) != 0) _control |= (byte)bit; else _control &= (byte)~bit;
        if ((_control & 0x10) != 0) _state = StateActive;
        else if (_state == StateActive)
        {
            if ((_mode & 0x04) != 0) _state = StateIdle;
            else { _state = StateDelay; _delayRemaining = SwitchOffDelayCycles; }
        }
    }
}
