namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Cycle-clocked, mono PCM output for the Apple II's toggling speaker soft switch.</summary>
public sealed class Apple2Speaker
{
    public const int SampleRate = 44_100;
    private const int BufferLength = 65_536;
    private const int SpeakerLevel = 8_192;
    private const int FilterCoefficient = 32_604;
    private readonly Lock _sync = new();
    private readonly short[] _samples = new short[BufferLength];
    private readonly short[] _generatedSamples = new short[BufferLength];
    private readonly int _clockHz;
    private int _readIndex;
    private int _writeIndex;
    private int _sampleCount;
    private int _generatedReadIndex;
    private int _generatedWriteIndex;
    private int _generatedCount;
    private long _lastCycle;
    private long _samplePhase;
    private int _speakerLevel;
    private int _previousInput;
    private int _filtered;

    private Func<int>? _extraAudioSample;

    public Apple2Speaker(int clockHz = Apple2Machine.ClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
    }

    public void SetExtraAudioSource(Func<int>? extraAudioSample)
    {
        lock (_sync) _extraAudioSample = extraAudioSample;
    }

    public void Toggle(long cpuCycle)
    {
        lock (_sync)
        {
            AdvanceToCycleUnsafe(cpuCycle);
            _speakerLevel = _speakerLevel == 0 ? SpeakerLevel : 0;
        }
    }

    public void AdvanceToCycle(long cpuCycle)
    {
        lock (_sync) AdvanceToCycleUnsafe(cpuCycle);
    }

    private void AdvanceToCycleUnsafe(long cpuCycle)
    {
        if (cpuCycle <= _lastCycle) return;
        long phase = _samplePhase + (cpuCycle - _lastCycle) * SampleRate;
        int samplesToGenerate = (int)(phase / _clockHz);
        _samplePhase = phase % _clockHz;
        _lastCycle = cpuCycle;
        for (int i = 0; i < samplesToGenerate; i++)
        {
            int input = _speakerLevel;
            _filtered = input - _previousInput + (int)(((long)_filtered * FilterCoefficient) >> 15);
            _previousInput = input;
            int mixed = _filtered + (_extraAudioSample?.Invoke() ?? 0);
            WriteSample((short)Math.Clamp(mixed, short.MinValue, short.MaxValue));
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        lock (_sync) return ReadRing(_samples, ref _readIndex, ref _sampleCount, destination);
    }

    public int ReadGeneratedSamples(Span<short> destination)
    {
        lock (_sync) return ReadRing(_generatedSamples, ref _generatedReadIndex, ref _generatedCount, destination);
    }

    public void Reset(long cpuCycle = 0)
    {
        lock (_sync)
        {
            _readIndex = 0;
            _writeIndex = 0;
            _sampleCount = 0;
            _generatedReadIndex = 0;
            _generatedWriteIndex = 0;
            _generatedCount = 0;
            _lastCycle = cpuCycle;
            _samplePhase = 0;
            _speakerLevel = 0;
            _previousInput = 0;
            _filtered = 0;
        }
    }

    private void WriteSample(short sample)
    {
        _samples[_writeIndex] = sample;
        _writeIndex = (_writeIndex + 1) % BufferLength;
        if (_sampleCount == BufferLength) _readIndex = (_readIndex + 1) % BufferLength;
        else _sampleCount++;

        _generatedSamples[_generatedWriteIndex] = sample;
        _generatedWriteIndex = (_generatedWriteIndex + 1) % BufferLength;
        if (_generatedCount == BufferLength) _generatedReadIndex = (_generatedReadIndex + 1) % BufferLength;
        else _generatedCount++;
    }

    private static int ReadRing(short[] samples, ref int readIndex, ref int sampleCount, Span<short> destination)
    {
        int count = Math.Min(destination.Length, sampleCount);
        int first = Math.Min(count, BufferLength - readIndex);
        samples.AsSpan(readIndex, first).CopyTo(destination);
        samples.AsSpan(0, count - first).CopyTo(destination[first..]);
        readIndex = (readIndex + count) % BufferLength;
        sampleCount -= count;
        return count;
    }
}
