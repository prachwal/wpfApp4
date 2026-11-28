using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// 1-bit keyboard click / CP/M bell tone generator driven by Z80 SIO channel B (<c>0x07</c> BEL)
/// synthesized to 44.1 kHz 16-bit mono PCM.
/// </summary>
public sealed class KayproBell(long clockHz) : IDevice, IAudioStreamSource
{
    private const int AudioSampleRate = 44_100;
    private const int ToneFrequencyHz = 950;
    private const short Amplitude = 4_000;
    private const int MaxBufferedSamples = AudioSampleRate;
    private const int BellSamples = AudioSampleRate / 10;

    private readonly Lock _gate = new();
    private readonly Queue<short> _samples = new();
    private long _sampleCycleRemainder;
    private int _toneSamplesRemaining;
    private double _phase;
    private short _lastSample;

    public string Name => "Kaypro keyboard bell";

    public int SampleRate => AudioSampleRate;

    public void Transmit(byte value)
    {
        if (value != 0x07)
        {
            return;
        }

        lock (_gate)
        {
            _toneSamplesRemaining = BellSamples;
            _phase = 0;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        lock (_gate)
        {
            long sampleNumerator = checked((cycles * AudioSampleRate) + _sampleCycleRemainder);
            long sampleCount = sampleNumerator / clockHz;
            _sampleCycleRemainder = sampleNumerator % clockHz;
            for (long index = 0; index < sampleCount; index++)
            {
                short sample = 0;
                if (_toneSamplesRemaining > 0)
                {
                    sample = (short)(Math.Sin(_phase * Math.Tau) * Amplitude);
                    _phase = (_phase + ((double)ToneFrequencyHz / AudioSampleRate)) % 1.0;
                    _toneSamplesRemaining--;
                }

                _samples.Enqueue(sample);
                if (_samples.Count > MaxBufferedSamples)
                {
                    _ = _samples.Dequeue();
                }
            }
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        lock (_gate)
        {
            int count = Math.Min(destination.Length, _samples.Count);
            for (int index = 0; index < count; index++)
            {
                _lastSample = destination[index] = _samples.Dequeue();
            }

            destination[count..].Fill(_lastSample);
            return count;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _samples.Clear();
            _sampleCycleRemainder = 0;
            _toneSamplesRemaining = 0;
            _phase = 0;
            _lastSample = 0;
        }
    }
}
