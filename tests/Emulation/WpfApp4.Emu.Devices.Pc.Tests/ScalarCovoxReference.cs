using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Pc.Tests;

internal sealed class ScalarCovoxReference
{
    private const int OutputSampleRate = 44_100;
    private const double Gain = 0.5;
    private static readonly double DcAlpha = Math.Exp(-2 * Math.PI * 10 / OutputSampleRate);
    private readonly long _clockHz;
    private readonly PcmRing _pcm;
    private long _position;
    private long _windowEnd;
    private long _weighted;
    private double _dcIn;
    private double _dcOut;
    private byte _lastValue = 0x80;

    public ScalarCovoxReference(long clockHz)
    {
        _clockHz = clockHz;
        _pcm = new PcmRing(OutputSampleRate, 16_384);
        _windowEnd = clockHz;
    }

    public (long Dropped, long Missing, int Buffered) AudioStats => _pcm.Stats;

    public void Write(byte value) => _lastValue = value;

    public void Advance(long cycles)
    {
        var end = _position + cycles * OutputSampleRate;
        while (_windowEnd <= end)
        {
            _weighted += (_lastValue - 0x80) * 256L * (_windowEnd - _position);
            _position = _windowEnd;
            Emit(_weighted / (double)_clockHz);
            _weighted = 0;
            _windowEnd += _clockHz;
        }
        _weighted += (_lastValue - 0x80) * 256L * (end - _position);
        _position = end;
    }

    public int Read(Span<short> destination) => _pcm.Read(destination);

    private void Emit(double average)
    {
        var x = average * Gain;
        var y = DcAlpha * (_dcOut + x - _dcIn);
        _dcIn = x;
        _dcOut = y;
        _pcm.Write((short)Math.Clamp(Math.Round(y), short.MinValue, short.MaxValue));
    }
}
