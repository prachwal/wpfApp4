using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.SinclairQl;

public sealed record QlSoundSnapshot(bool IsPlaying, int Pitch, double Phase, long DurationCycles,
    long SampleClockRemainder, short[] PendingSamples, int QueueRead, int QueueWrite, int QueueCount);

/// <summary>Sampled QL speaker driven by the IPC sound command.</summary>
public sealed class QlSound : IDevice, IStereoAudioStreamSource
{
    private const long CpuClockHz = SinclairQlProfile.CpuClockHz;
    private const int QueueFrames = 65_536;
    private const short Amplitude = 8_000;
    private readonly short[] _queue = new short[QueueFrames];
    private int _queueRead, _queueWrite, _queueCount;
    private bool _isPlaying;
    private int _pitch;
    private double _phase;
    private long _durationCycles;
    private long _sampleClockRemainder;

    public string Name => "Sinclair QL IPC sound";
    public int SampleRate => 44_100;
    public bool IsPlaying => _isPlaying;

    public void Start(byte pitch1, byte pitch2, short interval, short duration, sbyte pitchStep, byte wrap, byte random, byte fuzz)
    {
        _pitch = pitch1;
        _phase = 0;
        _sampleClockRemainder = 0;
        _durationCycles = duration == 0 ? 0 : Math.Abs((int)duration) * 540L;
        _isPlaying = true;
    }

    public void Stop()
    {
        _isPlaying = false;
        _durationCycles = 0;
        _queueRead = _queueWrite = _queueCount = 0;
    }

    public void Reset()
    {
        Stop();
        _pitch = 0;
        _phase = 0;
        _sampleClockRemainder = 0;
        _queueRead = _queueWrite = _queueCount = 0;
    }

    public void Advance(long cycles)
    {
        if (!_isPlaying || cycles <= 0) return;
        while (cycles > 0)
        {
            long step = cycles;
            if (_durationCycles > 0 && step > _durationCycles) step = _durationCycles;
            _sampleClockRemainder += step * SampleRate;
            while (_sampleClockRemainder >= CpuClockHz)
            {
                _sampleClockRemainder -= CpuClockHz;
                Enqueue(NextSample());
            }
            cycles -= step;
            if (_durationCycles > 0)
            {
                _durationCycles -= step;
                if (_durationCycles == 0) _isPlaying = false;
            }
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int read = Math.Min(destination.Length, _queueCount);
        for (int i = 0; i < read; i++)
        {
            destination[i] = _queue[_queueRead];
            _queueRead = (_queueRead + 1) & (QueueFrames - 1);
        }
        _queueCount -= read;
        destination[read..].Fill(read == 0 ? (short)0 : destination[read - 1]);
        return read;
    }

    public int ReadStereoSamples(Span<short> interleaved)
    {
        int frames = Math.Min(interleaved.Length / 2, _queueCount);
        for (int i = 0; i < frames; i++)
        {
            short sample = _queue[_queueRead];
            _queueRead = (_queueRead + 1) & (QueueFrames - 1);
            interleaved[i * 2] = sample;
            interleaved[i * 2 + 1] = sample;
        }
        _queueCount -= frames;
        short last = frames == 0 ? (short)0 : interleaved[(frames - 1) * 2];
        interleaved[(frames * 2)..].Fill(last);
        return frames;
    }

    public QlSoundSnapshot Capture() => new(_isPlaying, _pitch, _phase, _durationCycles, _sampleClockRemainder,
        (short[])_queue.Clone(), _queueRead, _queueWrite, _queueCount);

    public void Restore(QlSoundSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _isPlaying = snapshot.IsPlaying;
        _pitch = snapshot.Pitch;
        _phase = snapshot.Phase;
        _durationCycles = snapshot.DurationCycles;
        _sampleClockRemainder = snapshot.SampleClockRemainder;
        if (snapshot.PendingSamples is { Length: QueueFrames }) snapshot.PendingSamples.CopyTo(_queue, 0);
        _queueRead = snapshot.QueueRead;
        _queueWrite = snapshot.QueueWrite;
        _queueCount = snapshot.QueueCount;
    }

    private short NextSample()
    {
        // The IPC uses a switched speaker output. The divider is an approximation calibrated to BEEP 0,50 ≈ 189 Hz.
        double frequency = 9_600.0 / (_pitch + 1);
        _phase += frequency / SampleRate;
        if (_phase >= 1.0) _phase -= 1.0;
        return _phase < 0.5 ? Amplitude : (short)-Amplitude;
    }

    private void Enqueue(short sample)
    {
        if (_queueCount == QueueFrames)
        {
            _queueRead = (_queueRead + 1) & (QueueFrames - 1);
            _queueCount--;
        }
        _queue[_queueWrite] = sample;
        _queueWrite = (_queueWrite + 1) & (QueueFrames - 1);
        _queueCount++;
    }
}
