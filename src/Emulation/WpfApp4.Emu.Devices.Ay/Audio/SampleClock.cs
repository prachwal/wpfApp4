namespace WpfApp4.Emu.Devices.Audio;

public sealed class SampleClock
{
    private readonly long _clockHz;
    private readonly int _sampleRate;
    private long _remainder;
    public SampleClock(long clockHz, int sampleRate = 44_100)
    {
        _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
        _sampleRate = sampleRate > 0 && sampleRate <= clockHz ? sampleRate : throw new ArgumentOutOfRangeException(nameof(sampleRate));
    }
    public long CyclesToNextSample => Math.Max(1, (_clockHz - _remainder + _sampleRate - 1) / _sampleRate);
    public bool Consume(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cycles);
        if (cycles > CyclesToNextSample) throw new ArgumentOutOfRangeException(nameof(cycles), "Nie można pominąć granicy próbki.");
        _remainder += cycles * _sampleRate;
        if (_remainder < _clockHz) return false;
        _remainder -= _clockHz;
        return true;
    }
}
