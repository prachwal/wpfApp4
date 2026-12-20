namespace WpfApp4.Emu.Machines.Svi;

public sealed record SviCassetteState(byte[] Data, int BitIndex, long Phase, bool Playing, int FormatVersion = 0);

/// <summary>SVI CAS pulse widths at 44.1 kHz. Reference: https://github.com/mamedev/mame/blob/master/src/lib/formats/svi_cas.cpp</summary>
public sealed class SviCassetteDeck
{
    private const byte Long = 0, Short = 1, Start = 2, Gap = 3;
    private const int SampleRate = 44_100;
    private byte[] _data = [];
    private byte[] _pulses = [];
    private int _index;
    private long _phase;

    public bool Playing { get; private set; }
    public bool HasTape => _data.Length > 0;
    public bool InputHigh { get; private set; }

    public bool Load(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return false;
        _data = data.ToArray();
        _pulses = Decode(_data);
        Rewind();
        Playing = true;
        return true;
    }

    public bool Control(string action)
    {
        if (!HasTape) return false;
        switch (action.ToLowerInvariant())
        {
            case "play": Playing = _index < _pulses.Length; break;
            case "stop": Playing = false; InputHigh = false; break;
            case "rewind": Rewind(); break;
            case "eject": _data = []; _pulses = []; Rewind(); break;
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

    public void Advance(long cycles, bool motorOn)
    {
        if (!Playing || !motorOn) { InputHigh = false; return; }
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

    public SviCassetteState Capture() => new((byte[])_data.Clone(), _index, _phase, Playing, 1);

    public void Restore(SviCassetteState state)
    {
        ArgumentNullException.ThrowIfNull(state);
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
        _index = index;
        _phase = phase;
        Playing = state.Playing && index < pulses.Length;
        Advance(0, true);
    }

    private void Rewind() { _index = 0; _phase = 0; Playing = false; InputHigh = false; }
}
