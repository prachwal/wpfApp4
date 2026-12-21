using System.Buffers.Binary;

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
        if (data.Length >= 4 && data[..4].SequenceEqual("RIFF"u8))
        {
            _pulses = ReadWave(data);
            _data = data.ToArray();
            Rewind();
            return;
        }
        if (data.Length < 16 || !data[..6].SequenceEqual("SORDM5"u8)) throw new InvalidDataException("Invalid Sord M5 tape.");
        List<int> pulses = [];
        void Tone(bool bit)
        {
            int frequency = bit ? 3150 : 1575;
            pulses.Add(SordM5Bus.ClockHz / (frequency * 2));
            pulses.Add(SordM5Bus.ClockHz / frequency - SordM5Bus.ClockHz / (frequency * 2));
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
            for (int i = 0; i < filler * 8; i++) Tone(true);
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

    private static int[] ReadWave(ReadOnlySpan<byte> wave)
    {
        if (wave.Length < 12 || !wave.Slice(8, 4).SequenceEqual("WAVE"u8)) throw new InvalidDataException("Invalid WAV header.");
        int rate = 0, channels = 0, bits = 0;
        ReadOnlySpan<byte> samples = [];
        for (int pos = 12; pos <= wave.Length - 8;)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(wave[(pos + 4)..]);
            if (size < 0 || size > wave.Length - pos - 8) throw new InvalidDataException("Invalid WAV chunk.");
            var chunk = wave.Slice(pos + 8, size);
            if (wave.Slice(pos, 4).SequenceEqual("fmt "u8))
            {
                if (size < 16 || BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1) throw new InvalidDataException("Expected PCM WAV.");
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            else if (wave.Slice(pos, 4).SequenceEqual("data"u8)) samples = chunk;
            long next = (long)pos + 8 + size + (size & 1);
            if (next > wave.Length) break;
            pos = (int)next;
        }
        if (rate is < 1 or > 192_000 || channels is not (1 or 2) || bits is not (8 or 16))
            throw new InvalidDataException("Expected 8-bit or 16-bit PCM WAV.");
        int stride = channels * (bits / 8);
        if (samples.IsEmpty || samples.Length % stride != 0) throw new InvalidDataException("Invalid WAV samples.");
        List<int> pulses = [];
        bool level = false;
        long previous = 0;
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
            long cycle = Math.Max(previous + 1, (long)(i / stride) * SordM5Bus.ClockHz / rate);
            pulses.Add(checked((int)(cycle - previous)));
            previous = cycle;
            level = high;
        }
        long end = (long)(samples.Length / stride) * SordM5Bus.ClockHz / rate;
        if (end > previous) pulses.Add(checked((int)(end - previous)));
        if (pulses.Count == 0) throw new InvalidDataException("Empty WAV signal.");
        return [.. pulses];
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
        if (state.Data.Length == 0)
        {
            _data = [];
            _pulses = [];
            Rewind();
            return;
        }
        Load(state.Data);
        if (state.PulseIndex < 0 || state.PulseIndex > _pulses.Length) throw new InvalidDataException("Invalid tape position.");
        _index = state.PulseIndex; _remaining = state.Remaining; Level = state.Level; Playing = state.Playing && _index < _pulses.Length;
    }
}
