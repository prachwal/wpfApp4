using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Svi;

public sealed record SviCassetteState(byte[] Data, int BitIndex, long Phase, bool Playing, int FormatVersion = 0);

/// <summary>SVI CAS pulse widths at 44.1 kHz. Reference: https://github.com/mamedev/mame/blob/master/src/lib/formats/svi_cas.cpp</summary>
public sealed class SviCassetteDeck
{
    private const byte Long = 0, Short = 1, Start = 2, Gap = 3;
    private const int SampleRate = 44_100;
    private byte[] _data = [];
    private byte[] _pulses = [];
    private long[]? _waveEdges;
    private long _waveEnd;
    private int _index;
    private long _phase;

    public bool Playing { get; private set; }
    public bool HasTape => _data.Length > 0;
    public bool InputHigh { get; private set; }

    public bool Load(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return false;
        byte[] image = data.ToArray();
        if (data.Length >= 4 && data[..4].SequenceEqual("RIFF"u8))
        {
            (_waveEdges, _waveEnd) = ReadWave(data);
            _pulses = [];
        }
        else
        {
            _pulses = Decode(image);
            _waveEdges = null;
            _waveEnd = 0;
        }
        _data = image;
        Rewind();
        Playing = true;
        return true;
    }

    public bool Control(string action)
    {
        if (!HasTape) return false;
        switch (action.ToLowerInvariant())
        {
            case "play": Playing = _waveEdges is not null ? _phase < _waveEnd : _index < _pulses.Length; break;
            case "stop": Playing = false; InputHigh = false; break;
            case "rewind": Rewind(); break;
            case "eject": _data = []; _pulses = []; _waveEdges = null; _waveEnd = 0; Rewind(); break;
            default: return false;
        }
        return true;
    }

    private static bool IsMarker(ReadOnlySpan<byte> data)
    {
        if (data.Length < 17 || data[16] != 0x7f) return false;
        for (int i = 0; i < 16; i++) if (data[i] != 0x55) return false;
        return true;
    }

    private static byte[] Decode(byte[] data, List<int>? legacyPositions = null)
    {
        List<byte> pulses = [];
        for (int pos = 0; pos < data.Length;)
        {
            if (IsMarker(data.AsSpan(pos)))
            {
                if (pos != 0) pulses.Add(Gap);
                int pilot = pulses.Count;
                for (int i = 0; i < 1600; i++)
                {
                    pulses.Add(i % 4 == 0 ? Start : Long);
                    pulses.Add(Short);
                }
                // The old format represented the pilot as 128 raw bits.
                if (legacyPositions is not null)
                    for (int i = 0; i < 128; i++) legacyPositions.Add(pilot + i * 25);
                for (int bit = 7; bit >= 0; bit--)
                {
                    legacyPositions?.Add(pulses.Count);
                    pulses.Add((0x7f & (1 << bit)) != 0 ? Short : Start);
                }
                pos += 17;
                continue;
            }
            legacyPositions?.Add(pulses.Count);
            pulses.Add(Start);
            for (int bit = 7; bit >= 0; bit--)
            {
                legacyPositions?.Add(pulses.Count);
                pulses.Add((data[pos] & (1 << bit)) != 0 ? Short : Long);
            }
            pos++;
        }
        legacyPositions?.Add(pulses.Count);
        return [.. pulses];
    }

    private static int HighSamples(byte pulse) => pulse switch { Short => 9, Start => 21, _ => 18 };
    private static int Duration(byte pulse) => pulse switch { Short => 18, Start => 40, Gap => 24_220, _ => 37 };

    private static (long[] Edges, long End) ReadWave(ReadOnlySpan<byte> wave)
    {
        if (wave.Length < 12 || !wave.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Invalid WAV header.");
        int rate = 0, channels = 0, bits = 0, format = 0;
        ReadOnlySpan<byte> samples = [];
        for (int pos = 12; pos <= wave.Length - 8;)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(wave[(pos + 4)..]);
            if (size < 0 || size > wave.Length - pos - 8) throw new InvalidDataException("Invalid WAV chunk.");
            var chunk = wave.Slice(pos + 8, size);
            if (wave.Slice(pos, 4).SequenceEqual("fmt "u8))
            {
                if (size < 16) throw new InvalidDataException("Invalid WAV format.");
                format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            else if (wave.Slice(pos, 4).SequenceEqual("data"u8)) samples = chunk;
            long next = (long)pos + 8 + size + (size & 1);
            if (next > wave.Length) break;
            pos = (int)next;
        }
        if (format != 1 || rate is < 1 or > 192_000 || channels is not (1 or 2) || bits is not (8 or 16))
            throw new InvalidDataException("Expected 8-bit or 16-bit PCM WAV.");
        int stride = channels * (bits / 8);
        if (samples.IsEmpty || samples.Length % stride != 0) throw new InvalidDataException("Invalid WAV samples.");
        List<long> edges = [];
        bool level = false;
        for (int i = 0; i < samples.Length; i += stride)
        {
            int sum = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int offset = i + ch * (bits / 8);
                sum += bits == 8 ? samples[offset] - 128 : BinaryPrimitives.ReadInt16LittleEndian(samples[offset..]);
            }
            bool high = sum >= 0;
            if (high == level) continue;
            edges.Add((long)(i / stride) * SviBus.ClockHz / rate);
            level = high;
        }
        if (edges.Count == 0) throw new InvalidDataException("WAV contains no signal transitions.");
        return ([.. edges], (long)(samples.Length / stride) * SviBus.ClockHz / rate);
    }

    // perf-reviewed 2026-12-20: Release CAS, 5M ticks, 30.95 -> 30.81 ms, 40 B (stopwatch).
    public void Advance(long cycles, bool motorOn)
    {
        if (!Playing || !motorOn) { InputHigh = false; return; }
        if (_waveEdges is { } edges)
        {
            _phase = Math.Min(_waveEnd, _phase + cycles);
            while (_index < edges.Length && edges[_index] <= _phase) _index++;
            InputHigh = (_index & 1) != 0;
            if (_phase >= _waveEnd) { Playing = false; InputHigh = false; }
            return;
        }
        _phase += cycles * SampleRate;
        while (_index < _pulses.Length)
        {
            long duration = (long)Duration(_pulses[_index]) * SviBus.ClockHz;
            if (_phase < duration)
            {
                InputHigh = _pulses[_index] == Gap || _phase < (long)HighSamples(_pulses[_index]) * SviBus.ClockHz;
                return;
            }
            _phase -= duration;
            _index++;
        }
        Playing = false;
        InputHigh = false;
        _phase = 0;
    }

    public SviCassetteState Capture() => new((byte[])_data.Clone(), _index, _phase, Playing, _waveEdges is null ? 1 : 2);

    public void Restore(SviCassetteState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.FormatVersion == 2)
        {
            Load(state.Data);
            if (_waveEdges is null || state.BitIndex < 0 || state.BitIndex > _waveEdges.Length || state.Phase < 0 || state.Phase > _waveEnd)
                throw new InvalidDataException("Invalid SVI WAV state.");
            _index = state.BitIndex; _phase = state.Phase;
            Playing = state.Playing && _phase < _waveEnd;
            InputHigh = Playing && (_index & 1) != 0;
            return;
        }
        List<int>? positions = state.FormatVersion == 0 ? [] : null;
        byte[] pulses = Decode(state.Data, positions);
        int index = state.BitIndex;
        long phase = state.Phase;
        if (positions is not null)
        {
            if (index < 0 || index >= positions.Count || phase < 0 || phase >= SviBus.ClockHz)
                throw new InvalidDataException("Invalid SVI cassette state.");
            index = positions[index];
            phase = index < pulses.Length ? phase * Duration(pulses[index]) : 0;
        }
        if (index < 0 || index > pulses.Length || phase < 0 ||
            (index < pulses.Length && phase >= (long)Duration(pulses[index]) * SviBus.ClockHz))
            throw new InvalidDataException("Invalid SVI cassette state.");
        _data = (byte[])state.Data.Clone();
        _pulses = pulses;
        _waveEdges = null;
        _waveEnd = 0;
        _index = index;
        _phase = phase;
        Playing = state.Playing && index < pulses.Length;
        Advance(0, true);
    }

    private void Rewind() { _index = 0; _phase = 0; Playing = false; InputHigh = false; }
}
