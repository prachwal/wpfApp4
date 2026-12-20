namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordM5TapeState(byte[] Data, int PulseIndex, long Remaining, bool Level, bool Playing);

// SORDM5 CAS blocks use 1575/3150 Hz modulation. See MAME sord_cas.cpp for the format.
public sealed class SordM5CassetteDeck
{
    private byte[] _data = [];
    private int[] _pulses = [];
    private int _index;
    private long _remaining;
    public bool Level { get; private set; }
    public bool Playing { get; private set; }

    public void Load(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || !data[..6].SequenceEqual("SORDM5"u8)) throw new InvalidDataException("Invalid Sord M5 tape.");
        List<int> pulses = [];
        void Tone(bool bit)
        {
            int count = bit ? 4 : 2;
            for (int i = 0; i < count; i++)
                pulses.Add((int)((long)(i + 1) * SordM5Bus.ClockHz / (1575 * count) - (long)i * SordM5Bus.ClockHz / (1575 * count)));
        }
        pulses.Add(SordM5Bus.ClockHz);
        int pos = 16;
        while (pos < data.Length)
        {
            if (pos + 2 > data.Length || data[pos] is not ((byte)'H' or (byte)'D' or (byte)'E' or (byte)'F'))
                throw new InvalidDataException("Invalid Sord M5 tape block.");
            byte type = data[pos];
            int length = (data[pos + 1] == 0 ? 256 : data[pos + 1]) + 3;
            if (length > data.Length - pos) throw new InvalidDataException("Truncated Sord M5 tape block.");
            if (type == 'H') pulses.Add(SordM5Bus.ClockHz);
            int filler = type == 'H' ? 945 : type == 'D' ? 59 : 315;
            for (int i = 0; i < filler * 10; i++) Tone(true);
            for (int i = 0; i < length; i++)
            {
                byte b = data[pos + i];
                Tone(true); Tone(false);
                for (int bit = 0; bit < 8; bit++) Tone((b & (1 << bit)) != 0);
            }
            Tone(true);
            pos += length;
        }
        pulses.Add(SordM5Bus.ClockHz);
        _pulses = [.. pulses];
        _data = data.ToArray();
        Rewind();
    }

    public void Play() => Playing = _index < _pulses.Length;
    public void Stop() => Playing = false;
    public void Rewind() { _index = 0; _remaining = _pulses.Length == 0 ? 0 : _pulses[0]; Level = false; Playing = false; }
    public void Advance(long cycles)
    {
        if (!Playing) return;
        while (cycles >= _remaining && _index < _pulses.Length)
        {
            cycles -= _remaining;
            Level = !Level;
            if (++_index == _pulses.Length) { Playing = false; return; }
            _remaining = _pulses[_index];
        }
        _remaining -= cycles;
    }

    public SordM5TapeState Capture() => new(_data, _index, _remaining, Level, Playing);
    public void Restore(SordM5TapeState state)
    {
        if (state.Data.Length == 0) return;
        Load(state.Data);
        if (state.PulseIndex < 0 || state.PulseIndex > _pulses.Length) throw new InvalidDataException("Invalid tape position.");
        _index = state.PulseIndex; _remaining = state.Remaining; Level = state.Level; Playing = state.Playing && _index < _pulses.Length;
    }
}
