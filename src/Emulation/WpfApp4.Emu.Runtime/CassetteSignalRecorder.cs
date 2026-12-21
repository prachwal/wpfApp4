using System.Buffers.Binary;

namespace WpfApp4.Emu.Runtime;

public readonly record struct CassetteSignalEdge(long Cycle, bool Level, byte? Amplitude = null);
public sealed record CassetteSignalState(long Cycles, bool Level, CassetteSignalEdge[] Edges, bool Recording, byte? Amplitude = null);

/// <summary>Records the cassette output line in machine clock cycles while the tape motor runs.</summary>
public sealed class CassetteSignalRecorder
{
    private readonly List<CassetteSignalEdge> _edges = [];
    private long _cycles;
    private bool _level;
    private byte? _amplitude;

    public bool IsRecording { get; private set; }
    public bool HasSignal => _cycles > 0;

    public void Start()
    {
        _edges.Clear();
        _cycles = 0;
        _level = false;
        _amplitude = null;
        IsRecording = true;
    }

    public void Stop() => IsRecording = false;

    public void Advance(long cycles, bool level, bool motorOn)
    {
        if (!IsRecording || !motorOn || cycles <= 0) return;
        if (_edges.Count == 0 || level != _level || _amplitude.HasValue)
        {
            _edges.Add(new(_cycles, level));
            _level = level;
            _amplitude = null;
        }
        _cycles = checked(_cycles + cycles);
    }

    /// <summary>Records a six-bit DAC level without discarding intermediate levels.</summary>
    public void AdvanceLevel(long cycles, byte amplitude, bool motorOn)
    {
        if (!IsRecording || !motorOn || cycles <= 0) return;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amplitude, (byte)63);
        if (_edges.Count == 0 || _amplitude != amplitude)
        {
            _level = amplitude >= 32;
            _amplitude = amplitude;
            _edges.Add(new(_cycles, _level, amplitude));
        }
        _cycles = checked(_cycles + cycles);
    }

    public byte[] ToWave(int clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        const int rate = 44_100;
        int samples = checked((int)((Int128)_cycles * rate / clockHz));
        byte[] wave = new byte[checked(44 + samples * 2)];
        "RIFF"u8.CopyTo(wave);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
        "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), 16);
        "data"u8.CopyTo(wave.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), samples * 2);
        Span<byte> pcm = wave.AsSpan(44);
        for (int i = 0; i < _edges.Count; i++)
        {
            int start = (int)((Int128)_edges[i].Cycle * rate / clockHz);
            int end = i + 1 < _edges.Count ? (int)((Int128)_edges[i + 1].Cycle * rate / clockHz) : samples;
            short value = _edges[i].Amplitude is { } amplitude
                ? (short)(-16384 + amplitude * 32768 / 63)
                : _edges[i].Level ? (short)16384 : (short)-16384;
            for (int sample = start; sample < end; sample++)
                BinaryPrimitives.WriteInt16LittleEndian(pcm.Slice(sample * 2, 2), value);
        }
        return wave;
    }

    public CassetteSignalState Capture() => new(_cycles, _level, _edges.ToArray(), IsRecording, _amplitude);

    public void Restore(CassetteSignalState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _cycles = state.Cycles;
        _level = state.Level;
        _amplitude = state.Amplitude;
        _edges.Clear();
        _edges.AddRange(state.Edges);
        IsRecording = state.Recording;
    }
}
