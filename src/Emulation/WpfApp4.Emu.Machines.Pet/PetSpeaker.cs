using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Głośnik PET odtwarzający poziom wyjściowy VIA CB2.</summary>
public sealed class PetSpeaker(long clockHz) : IDevice, IAudioStreamSource
{
    private const int AudioSampleRate = 44_100;
    private const short Amplitude = 4_000;
    private const int MaxBufferedSamples = AudioSampleRate;
    private readonly object _gate = new();
    private readonly Queue<short> _samples = new();
    private long _sampleCycleRemainder;
    private volatile bool _level;
    private short _lastSample;

    public string Name => "PET CB2 speaker";
    public int SampleRate => AudioSampleRate;

    public void SetOutput(bool level) => _level = level;

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        lock (_gate)
        {
            var sampleNumerator = checked(cycles * AudioSampleRate + _sampleCycleRemainder);
            var sampleCount = sampleNumerator / clockHz;
            _sampleCycleRemainder = sampleNumerator % clockHz;
            var sample = _level ? Amplitude : (short)-Amplitude;
            for (var index = 0L; index < sampleCount; index++)
            {
                _samples.Enqueue(sample);
                if (_samples.Count > MaxBufferedSamples) _samples.Dequeue();
            }
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        lock (_gate)
        {
            var count = Math.Min(destination.Length, _samples.Count);
            for (var index = 0; index < count; index++) _lastSample = destination[index] = _samples.Dequeue();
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
            _level = false;
            _lastSample = 0;
        }
    }
}
