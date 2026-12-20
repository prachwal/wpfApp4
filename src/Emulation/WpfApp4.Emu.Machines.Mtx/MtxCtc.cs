namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxCtcSnapshot(byte[] Control, int[] Constant, int[] Counter, long[] Prescale, bool[] Running, bool[] Pending, byte Vector, long ExternalPhase);

/// <summary>MTX Z80 CTC, including the video and cassette external inputs.</summary>
public sealed class MtxCtc
{
    private readonly byte[] _control = new byte[4];
    private readonly int[] _constant = new int[4], _counter = new int[4];
    private readonly long[] _prescale = new long[4];
    private readonly bool[] _running = new bool[4], _pending = new bool[4];
    private byte _vector;
    private long _externalPhase;

    public MtxCtc() => Reset();
    public byte? InterruptVector
    {
        get
        {
            for (int i = 0; i < 4; i++) if (_pending[i]) return (byte)(_vector | (i << 1));
            return null;
        }
    }
    public void Reset()
    {
        Array.Fill(_control, (byte)3);
        Array.Clear(_constant); Array.Clear(_counter); Array.Clear(_prescale);
        Array.Clear(_running); Array.Clear(_pending); _vector = 0; _externalPhase = 0;
    }
    public byte Read(int channel) => unchecked((byte)_counter[channel]);
    public void Write(int channel, byte value)
    {
        if ((_control[channel] & 4) != 0)
        {
            _constant[channel] = value == 0 ? 256 : value;
            _counter[channel] = _constant[channel];
            _control[channel] &= 0xf9;
            _prescale[channel] = 0;
            _running[channel] = (_control[channel] & 0x48) == 0;
        }
        else if ((value & 1) != 0)
        {
            _control[channel] = value;
            if ((value & 2) != 0)
            {
                _running[channel] = false;
                _pending[channel] = false;
                _prescale[channel] = 0;
            }
        }
        else if (channel == 0) _vector = (byte)(value & 0xf8);
    }
    public void Trigger(int channel)
    {
        if ((_control[channel] & 6) != 0) return;
        if ((_control[channel] & 0x40) != 0) Count(channel, 1);
        else _running[channel] = true;
    }
    private void Count(int channel, long ticks)
    {
        if (_constant[channel] == 0 || ticks == 0) return;
        if (ticks < _counter[channel]) { _counter[channel] -= (int)ticks; return; }
        ticks -= _counter[channel];
        if ((_control[channel] & 0x80) != 0) _pending[channel] = true;
        _counter[channel] = _constant[channel] - (int)(ticks % _constant[channel]);
    }
    public void Advance(long cycles)
    {
        _externalPhase += cycles;
        long externalTicks = _externalPhase / 13;
        _externalPhase %= 13;
        for (int i = 0; i < 4; i++)
        {
            if ((_control[i] & 6) != 0) continue;
            if ((_control[i] & 0x40) != 0)
            {
                if (i is 1 or 2) Count(i, externalTicks);
            }
            else if (_running[i])
            {
                int divisor = (_control[i] & 0x20) != 0 ? 256 : 16;
                _prescale[i] += cycles;
                Count(i, _prescale[i] / divisor);
                _prescale[i] %= divisor;
            }
        }
    }
    public void Acknowledge()
    {
        for (int i = 0; i < 4; i++) if (_pending[i]) { _pending[i] = false; break; }
    }
    public MtxCtcSnapshot Capture() => new((byte[])_control.Clone(), (int[])_constant.Clone(), (int[])_counter.Clone(),
        (long[])_prescale.Clone(), (bool[])_running.Clone(), (bool[])_pending.Clone(), _vector, _externalPhase);
    public void Restore(MtxCtcSnapshot state)
    {
        state.Control.CopyTo(_control, 0); state.Constant.CopyTo(_constant, 0); state.Counter.CopyTo(_counter, 0);
        state.Prescale.CopyTo(_prescale, 0); state.Running.CopyTo(_running, 0); state.Pending.CopyTo(_pending, 0);
        _vector = state.Vector; _externalPhase = state.ExternalPhase;
    }
}
