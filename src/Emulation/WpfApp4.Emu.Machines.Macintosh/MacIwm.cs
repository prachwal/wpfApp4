using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacIwmSnapshot(byte Phases, byte Control, byte Mode, byte State, long DelayRemaining, byte Rsh = 0, byte Data = 0, bool Reading = false, MacSonyDriveSnapshot? Drive = null, byte Whd = 0xBF, byte Wsh = 0, int WriteBits = 0, bool Writing = false, bool WriteStarted = false, MacSonyDriveSnapshot? ExternalDrive = null);

/// <summary>
/// Apple IWM: state lines, mode and status registers and the read path from the internal <see cref="MacSonyDrive"/>.
/// The 16 lines (CA0-CA2, LSTRB, ENABLE, drive select, Q6, Q7) are set by accessing address <c>$DFE1FF + n*$200</c> (even n
/// clears, odd n sets). Q6/Q7 pick the register read: 00 data ($FF while idle), 01 status (bit 7 drive sense, bit 5 enabled,
/// bits 4-0 mode), 10 write handshake ($BF idle), 11 $FF. Switching ENABLE off keeps the chip active for 8388608 clocks unless
/// mode bit 2 is set. Behaviour: MAME iwm.cpp (secondary source).
/// Read path: one disk bit every 2 us (15.667 CPU cycles) is shifted in; a byte is complete when its top bit is set, it stays in
/// the data register and is cleared 14 clocks after an access (asynchronous mode; synchronous mode is treated the same).
/// Write path (asynchronous mode): with ENABLE and Q7 set the chip is in write state. The first byte written to the data register
/// (Q6 and Q7 set, odd line) starts the shift register; a byte is moved into it every 8 cells and handshake bit 7 (read with Q6
/// clear, Q7 set) goes high then, telling the program to supply the next byte. Bit 6 stays high while writing; if the register
/// is still empty when the next byte is due, the write stops (underrun, bit 6 low). Every bit shifted out is a flux change when
/// 1, handed to <see cref="MacSonyDrive.WriteBit"/>. Behaviour: MAME iwm.cpp (secondary source), without its sub-cell timing.
/// A second (external) drive is absent: its sense line reads high.
/// </summary>
public sealed class MacIwm : IDevice
{
    public const long SwitchOffDelayCycles = 8_388_608;
    private const long BitMilliCycles = 15_667; // 2 us at 7.8336 MHz, in thousandths of a CPU cycle (the drive can lengthen it)
    private const byte StateIdle = 0, StateActive = 1, StateDelay = 2;
    private byte _phases, _control, _mode, _state = StateIdle, _rsh, _data;
    private long _delayRemaining, _now, _bitDue = BitMilliCycles, _clearAt;
    private bool _reading, _writing, _writeStarted, _underrun; // _underrun: write state ended by an underrun; it lasts until Q7 or ENABLE is cleared
    private byte _whd = 0xBF, _wsh;
    private int _writeBits;

    public MacIwm() : this(new MacSonyDrive(2)) { }
    public MacIwm(MacSonyDrive drive, MacSonyDrive? external = null) { Drive = drive ?? throw new ArgumentNullException(nameof(drive)); External = external; }

    public string Name => "IWM";
    /// <summary>The internal drive (drive 1).</summary>
    public MacSonyDrive Drive { get; }
    /// <summary>The drive on the external connector (drive 2, ENABLE/DRIVE select line 5); null = nothing is plugged in and the chip reads it as absent.</summary>
    public MacSonyDrive? External { get; }
    /// <summary>The drive the select line points at; null when that connector has no drive.</summary>
    public MacSonyDrive? ActiveDrive => SecondDriveSelected ? External : Drive;
    public int Mode => _mode;
    public int Phases => _phases;
    public bool Enabled => _state == StateActive;
    public bool SecondDriveSelected => (_control & 0x20) != 0;
    /// <summary>VIA PA5: head select and the fourth bit of the drive register number.</summary>
    public bool Sel { get; set; }

    public byte Read(int line)
    {
        Control(line);
        return (_control & 0xC0) switch
        {
            0x00 => _state != StateIdle ? _data : (byte)0xFF,
            0x40 => (byte)((_state != StateIdle ? 0x20 : 0) | _mode | (SenseLine() ? 0x80 : 0)),
            0x80 => _whd,
            _ => 0xFF,
        };
    }

    public void Write(int line, byte value)
    {
        Control(line);
        if ((_control & 0xC0) != 0xC0 || (line & 1) == 0) return;
        if (_state == StateIdle) _mode = (byte)(value & 0x1F);
        else { _data = value; _whd &= 0x7F; }
    }

    // perf-reviewed 2026-12-11 (write path added, same day): the write branch runs only while the chip is in write state, one cell per 15.7 cycles, no allocation; the idle path is unchanged. 1M CPU cycles, Release, best of 5: 42.2 (first run after build) / 26.1 / 29.6 ms, 0 B, inside the 17-31 ms noise measured before the write path.
    // perf-reviewed 2026-12-11: idle (drive not spinning) costs one multiply-add and three field checks per call and allocates nothing; a spinning disk does one shift per 15.7 cycles. 1M CPU cycles, Release, best of 5 per run: with the device 30.8/17.6/30.7/31.5 ms (4 runs), without 38.1/25.4/30.8/31.1/29.7 ms (5 runs), noise about 10 ms, 0 B both.
    public void Advance(long cycles)
    {
        _now += cycles * 1000;
        if (_state == StateDelay)
        {
            _delayRemaining -= cycles;
            if (_delayRemaining <= 0) { _state = StateIdle; _delayRemaining = 0; _reading = false; }
        }
        MacSonyDrive? drive = ActiveDrive;
        if (drive is null || !drive.Spinning) { _bitDue = _now + BitMilliCycles; if (_clearAt != 0 && _clearAt <= _now) { _data = 0; _clearAt = 0; } return; }
        bool read = _reading && _state != StateIdle, write = _writing;
        int side = Sel ? 1 : 0;
        long cell = drive.CellMilliCycles;
        while (_bitDue <= _now)
        {
            if (_clearAt != 0 && _clearAt <= _bitDue) { _data = 0; _clearAt = 0; }
            if (write)
            {
                if (_writeBits == 0)
                {
                    if ((_whd & 0x80) == 0) { _wsh = _data; _whd |= 0x80; _writeBits = 8; _writeStarted = true; }
                    else if (_writeStarted) { StopWriting(); _underrun = true; write = false; }
                }
                if (_writeBits > 0) { drive.WriteBit(side, (_wsh & 0x80) != 0); _wsh <<= 1; _writeBits--; }
                else drive.Skip(1);
                _bitDue += cell;
            }
            else if (read)
            {
                _rsh = (byte)((_rsh << 1) | (drive.NextBit(side) ? 1 : 0));
                if ((_rsh & 0x80) != 0) { _data = _rsh; _rsh = 0; _clearAt = 0; }
                _bitDue += cell;
            }
            else
            {
                long cells = (_now - _bitDue) / cell + 1;
                drive.Skip((int)Math.Min(cells, int.MaxValue));
                _bitDue += cells * cell;
            }
        }
        if (_clearAt != 0 && _clearAt <= _now) { _data = 0; _clearAt = 0; }
    }

    public void Reset() { StopWriting(); _underrun = false; _phases = 0; _control = 0; _mode = 0; _state = StateIdle; _delayRemaining = 0; _rsh = 0; _data = 0; _clearAt = 0; _reading = false; _whd = 0xBF; Drive.Reset(); External?.Reset(); }

    public MacIwmSnapshot Capture() => new(_phases, _control, _mode, _state, _delayRemaining, _rsh, _data, _reading, Drive.Capture(), _whd, _wsh, _writeBits, _writing, _writeStarted, External?.Capture());

    public void Restore(MacIwmSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _phases = (byte)(s.Phases & 0x0F); _control = s.Control; _mode = (byte)(s.Mode & 0x1F);
        _state = s.State <= StateDelay ? s.State : StateIdle; _delayRemaining = _state == StateDelay ? Math.Max(1, s.DelayRemaining) : 0;
        _rsh = s.Rsh; _data = s.Data; _reading = s.Reading && _state != StateIdle; _clearAt = 0; _bitDue = _now + BitMilliCycles;
        _writing = s.Writing && _state == StateActive && (_control & 0x80) != 0; _whd = s.Whd; _wsh = s.Wsh; _writeBits = Math.Clamp(s.WriteBits, 0, 8); _writeStarted = s.WriteStarted && _writing; _underrun = !_writing && _state == StateActive && (_control & 0x80) != 0 && (_whd & 0x40) == 0;
        if (s.Drive is not null) Drive.Restore(s.Drive);
        if (s.ExternalDrive is not null) External?.Restore(s.ExternalDrive);
    }

    /// <summary>Status bit 7: the selected drive's answer; an idle chip, or the absent external drive, reads high.</summary>
    private bool SenseLine() => _state == StateIdle || ActiveDrive is not { } drive || drive.Sense((_phases & 7) | (Sel ? 8 : 0));

    private void Control(int line)
    {
        line &= 15;
        bool secondBefore = SecondDriveSelected;
        int bit = 1 << (line >> 1);
        bool strobeBefore = (_phases & 8) != 0;
        if (line < 8) { if ((line & 1) != 0) _phases |= (byte)bit; else _phases &= (byte)~bit; }
        else if ((line & 1) != 0) _control |= (byte)bit; else _control &= (byte)~bit;
        if (SecondDriveSelected != secondBefore) StopWriting(); // the head that was writing is not the one under the chip any more
        if (line < 8 && !strobeBefore && (_phases & 8) != 0) ActiveDrive?.Command((_phases & 7) | (Sel ? 8 : 0));
        if ((_control & 0x10) != 0) _state = StateActive;
        else if (_state == StateActive)
        {
            if ((_mode & 0x04) != 0) { _state = StateIdle; _reading = false; }
            else { _state = StateDelay; _delayRemaining = SwitchOffDelayCycles; }
        }
        if (_state != StateIdle && (_control & 0x80) == 0)
        {
            if (!_reading) { _reading = true; _rsh = 0; _data = 0; }
            if ((_data & 0x80) != 0) _clearAt = _now + 14_000;
        }
        else if ((_control & 0x80) != 0 || _state == StateIdle) _reading = false;
        bool write = _state == StateActive && (_control & 0x80) != 0;
        if (write && !_writing && !_underrun) { _writing = true; _writeStarted = false; _writeBits = 0; _whd = 0xFF; }
        else if (!write) { StopWriting(); _underrun = false; }
    }

    /// <summary>Leaves write state (Q7 or ENABLE cleared, underrun, reset): the head stops and the written track goes back into the image.</summary>
    private void StopWriting()
    {
        if (!_writing) return;
        _writing = false; _writeBits = 0; _whd &= 0xBF;
        FlushWrites();
    }

    /// <summary>Puts the track under each head, if it was written, back into its image.</summary>
    public void FlushWrites() { Drive.FlushWrites(); External?.FlushWrites(); }
}
