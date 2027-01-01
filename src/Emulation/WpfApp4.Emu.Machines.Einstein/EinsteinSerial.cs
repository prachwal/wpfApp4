namespace WpfApp4.Emu.Machines.Einstein;

public sealed record EinsteinSerialState(byte Mode, byte Command, byte Stage, byte Status, byte? Rx, byte? Tx,
    byte[] Incoming, long RxTicks, long TxTicks, byte[] Control, int[] Constant, int[] Count,
    long[] Prescale, bool[] Running, bool[] Pending, byte Vector, long ClockPhase);

/// <summary>uPD8251A clocked by Z80 CTC channels 0 and 1 on the Einstein.</summary>
public sealed class EinsteinSerial
{
    private readonly byte[] _control = new byte[4];
    private readonly int[] _constant = new int[4], _count = new int[4];
    private readonly long[] _prescale = new long[4];
    private readonly bool[] _running = new bool[4], _pending = new bool[4];
    private readonly Queue<byte> _incoming = new();
    private byte _mode, _command, _stage, _status, _vector;
    private byte? _rx, _tx;
    private long _rxTicks, _txTicks, _clockPhase;
    public event Action<byte>? Transmitted;
    public bool TryReceive(byte value) { if (_incoming.Count >= 256) return false; _incoming.Enqueue(value); return true; }
    public byte? InterruptVector
    {
        get { for (int i = 0; i < 4; i++) if (_pending[i]) return (byte)(_vector | (i << 1)); return null; }
    }
    public void Acknowledge() { for (int i = 0; i < 4; i++) if (_pending[i]) { _pending[i] = false; return; } }
    public EinsteinSerial() => Reset();
    public void Reset()
    {
        Array.Fill(_control, (byte)3); Array.Clear(_constant); Array.Clear(_count); Array.Clear(_prescale);
        Array.Clear(_running); Array.Clear(_pending); _incoming.Clear();
        _mode = _command = _vector = 0; _stage = 0; _status = 5; _rx = _tx = null;
        _rxTicks = _txTicks = _clockPhase = 0;
    }
    public byte ReadData() { byte value = _rx ?? 0; _rx = null; _status &= 0xfd; return value; }
    public byte ReadStatus() => (byte)(_status | 0x80); // DSR asserted by the virtual RS-232 endpoint
    public void WriteData(byte value)
    {
        if ((_command & 1) == 0 || _tx.HasValue) return;
        _tx = value; _txTicks = FrameTicks(); _status &= 0xfa;
    }
    public void WriteControl(byte value)
    {
        if (_stage == 0) { _mode = value; _stage = (byte)((value & 3) == 0 ? ((value & 0x80) != 0 ? 2 : 1) : 3); return; }
        if (_stage < 3) { _stage = 3; return; }
        if ((value & 0x40) != 0) { _mode = _command = 0; _stage = 0; _status = 5; _rx = _tx = null; _rxTicks = _txTicks = 0; return; }
        _command = value;
        if ((value & 0x10) != 0) _status &= 0xc7;
        if ((value & 4) == 0) { _rx = null; _status &= 0xfd; _rxTicks = 0; }
    }
    private long FrameTicks()
    {
        int divisor = (_mode & 3) switch { 2 => 16, 3 => 64, _ => 1 };
        int bits = 1 + 5 + ((_mode >> 2) & 3) + ((_mode & 0x10) != 0 ? 1 : 0)
            + (((_mode >> 6) & 3) switch { 2 => 2, 3 => 2, _ => 1 });
        return (long)divisor * bits;
    }
    public byte ReadCtc(int ch) => unchecked((byte)_count[ch]);
    public void WriteCtc(int ch, byte value)
    {
        if ((_control[ch] & 4) != 0)
        {
            _constant[ch] = value == 0 ? 256 : value; _count[ch] = _constant[ch];
            _control[ch] &= 0xf9; _prescale[ch] = 0; _running[ch] = (_control[ch] & 0x48) == 0;
        }
        else if ((value & 1) != 0)
        {
            _control[ch] = value;
            if ((value & 2) != 0) { _running[ch] = false; _pending[ch] = false; }
        }
        else if (ch == 0) _vector = (byte)(value & 0xf8);
    }
    private long Count(int ch, long ticks)
    {
        if (ticks <= 0 || _constant[ch] == 0) return 0;
        if (ticks < _count[ch]) { _count[ch] -= (int)ticks; return 0; }
        ticks -= _count[ch]; long pulses = 1 + ticks / _constant[ch];
        _count[ch] = _constant[ch] - (int)(ticks % _constant[ch]);
        if ((_control[ch] & 0x80) != 0) _pending[ch] = true;
        return pulses;
    }
    public void Advance(long cycles)
    {
        _clockPhase += cycles;
        long input = _clockPhase / 2; _clockPhase %= 2;
        long previous = 0;
        for (int ch = 0; ch < 4; ch++)
        {
            if ((_control[ch] & 6) != 0) continue;
            long pulses;
            if ((_control[ch] & 0x40) != 0) pulses = Count(ch, ch < 3 ? input : previous);
            else if (_running[ch])
            {
                int divisor = (_control[ch] & 0x20) != 0 ? 256 : 16;
                _prescale[ch] += cycles; pulses = Count(ch, _prescale[ch] / divisor); _prescale[ch] %= divisor;
            }
            else pulses = 0;
            previous = pulses;
            if (ch == 0 && pulses != 0 && _tx is { } tx && (_command & 1) != 0)
            {
                _txTicks -= pulses;
                if (_txTicks <= 0) { _tx = null; _status |= 5; Transmitted?.Invoke(tx); }
            }
            if (ch == 1 && pulses != 0 && (_command & 4) != 0 && _incoming.Count != 0)
            {
                if (_rxTicks == 0) _rxTicks = FrameTicks();
                _rxTicks -= pulses;
                while (_rxTicks <= 0 && _incoming.Count != 0)
                {
                    byte value = _incoming.Dequeue();
                    if (_rx.HasValue) _status |= 0x10;
                    _rx = value; _status |= 2; _rxTicks += FrameTicks();
                }
                if (_incoming.Count == 0) _rxTicks = 0;
            }
        }
    }
    public EinsteinSerialState Capture() => new(_mode, _command, _stage, _status, _rx, _tx, [.. _incoming],
        _rxTicks, _txTicks, (byte[])_control.Clone(), (int[])_constant.Clone(), (int[])_count.Clone(),
        (long[])_prescale.Clone(), (bool[])_running.Clone(), (bool[])_pending.Clone(), _vector, _clockPhase);
    public void Restore(EinsteinSerialState s)
    {
        _mode = s.Mode; _command = s.Command; _stage = s.Stage; _status = s.Status; _rx = s.Rx; _tx = s.Tx;
        _incoming.Clear(); foreach (byte value in s.Incoming) _incoming.Enqueue(value);
        _rxTicks = s.RxTicks; _txTicks = s.TxTicks; s.Control.CopyTo(_control, 0); s.Constant.CopyTo(_constant, 0);
        s.Count.CopyTo(_count, 0); s.Prescale.CopyTo(_prescale, 0); s.Running.CopyTo(_running, 0);
        s.Pending.CopyTo(_pending, 0); _vector = s.Vector; _clockPhase = s.ClockPhase;
    }
}
