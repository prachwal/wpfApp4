namespace WpfApp4.Emu.Machines.Svi;

public sealed record SviCassetteState(byte[] Data, int BitIndex, long Phase, bool Playing);

/// <summary>SVI cassette pulse encoding, MSB first. Reference: https://wiki.kasettilamerit.fi/wiki/index.php/Spectravideo</summary>
public sealed class SviCassetteDeck
{
    private byte[] _data = [];
    private bool[] _bits = [];
    private int _bitIndex;
    private long _phase;

    public bool Playing { get; private set; }
    public bool HasTape => _data.Length > 0;
    public bool InputHigh { get; private set; }

    public bool Load(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return false;
        _data = data.ToArray();
        _bits = Decode(_data);
        Rewind();
        Playing = true;
        return true;
    }

    public bool Control(string action)
    {
        if (!HasTape) return false;
        switch (action.ToLowerInvariant())
        {
            case "play": Playing = _bitIndex < BitCount; break;
            case "stop": Playing = false; InputHigh = false; break;
            case "rewind": Rewind(); break;
            case "eject": _data = []; _bits = []; Rewind(); break;
            default: return false;
        }
        return true;
    }

    // Pilot and sync bytes are unframed. Data bytes have a long start pulse.
    private int BitCount => _bits.Length;

    private static bool[] Decode(byte[] data)
    {
        List<bool> bits = [];
        for (int i = 0; i < data.Length;)
        {
            int end = i;
            while (end < data.Length && data[end] == 0x55) end++;
            bool pilot = end - i >= 16 && end < data.Length && data[end] == 0x7F;
            if (pilot)
            {
                for (; i <= end; i++) AppendByte(bits, data[i]);
            }
            else
            {
                bits.Add(false);
                AppendByte(bits, data[i++]);
            }
        }
        return [.. bits];
    }

    private static void AppendByte(List<bool> bits, byte value)
    {
        for (int bit = 7; bit >= 0; bit--) bits.Add((value & (1 << bit)) != 0);
    }

    public void Advance(long cycles, bool motorOn)
    {
        if (!Playing || !motorOn) { InputHigh = false; return; }
        _phase += cycles * 1200;
        while (_phase >= SviBus.ClockHz && _bitIndex < BitCount)
        {
            _phase -= SviBus.ClockHz;
            _bitIndex++;
        }
        if (_bitIndex >= BitCount) { Playing = false; InputHigh = false; return; }
        int halfWaves = _bits[_bitIndex] ? 8 : 4;
        InputHigh = (_phase * halfWaves / SviBus.ClockHz & 1) == 0;
    }

    public SviCassetteState Capture() => new((byte[])_data.Clone(), _bitIndex, _phase, Playing);

    public void Restore(SviCassetteState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        bool[] bits = Decode(state.Data);
        if (state.BitIndex < 0 || state.BitIndex > bits.Length || state.Phase < 0 || state.Phase >= SviBus.ClockHz)
            throw new InvalidDataException("Invalid SVI cassette state.");
        _data = (byte[])state.Data.Clone();
        _bits = bits;
        _bitIndex = state.BitIndex;
        _phase = state.Phase;
        Playing = state.Playing && _bitIndex < BitCount;
        Advance(0, true);
    }

    private void Rewind() { _bitIndex = 0; _phase = 0; Playing = false; InputHigh = false; }
}
