namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcCassetteTransmitState(bool[] Bits, int HalfWavesRemaining, long CyclesRemaining, int Fraction, bool Level, bool Bit);

/// <summary>BBC cassette FSK: 1200 Hz for zero and 2400 Hz for one at 1200 baud.</summary>
public sealed class BbcCassetteTransmitter
{
    private readonly Queue<bool> _bits = new();
    private int _halfWavesRemaining;
    private long _cyclesRemaining;
    private int _fraction;
    private bool _level;
    private bool _bit;

    public void Enqueue(byte value, byte control)
    {
        int format = (control >> 2) & 7;
        int dataBits = format < 4 ? 7 : 8;
        bool parity = format < 4 || format >= 6;
        bool odd = format is 1 or 3 or 7;
        int stops = format is 0 or 1 or 4 ? 2 : 1;
        _bits.Enqueue(false);
        int ones = 0;
        for (int i = 0; i < dataBits; i++)
        {
            bool bit = (value & (1 << i)) != 0;
            _bits.Enqueue(bit);
            if (bit) ones++;
        }
        if (parity) _bits.Enqueue(((ones & 1) != 0) ^ odd);
        for (int i = 0; i < stops; i++) _bits.Enqueue(true);
    }

    public void Advance(long cycles, Action<long, bool> sample)
    {
        while (cycles > 0)
        {
            if (_cyclesRemaining == 0)
            {
                if (_halfWavesRemaining == 0)
                {
                    _bit = !_bits.TryDequeue(out bool next) || next;
                    _halfWavesRemaining = _bit ? 4 : 2;
                }
                _level = !_level;
                _halfWavesRemaining--;
                _fraction += BbcMicroBus.ClockHz * (_bit ? 1 : 2);
                _cyclesRemaining = _fraction / 4800;
                _fraction %= 4800;
            }
            long elapsed = Math.Min(cycles, _cyclesRemaining);
            sample(elapsed, _level);
            cycles -= elapsed;
            _cyclesRemaining -= elapsed;
        }
    }

    public BbcCassetteTransmitState Capture() => new(_bits.ToArray(), _halfWavesRemaining, _cyclesRemaining, _fraction, _level, _bit);

    public void Restore(BbcCassetteTransmitState? state)
    {
        _bits.Clear();
        _halfWavesRemaining = state?.HalfWavesRemaining ?? 0;
        _cyclesRemaining = state?.CyclesRemaining ?? 0;
        _fraction = state?.Fraction ?? 0;
        _level = state?.Level ?? false;
        _bit = state?.Bit ?? false;
        if (state is not null) foreach (bool bit in state.Bits) _bits.Enqueue(bit);
    }
}
