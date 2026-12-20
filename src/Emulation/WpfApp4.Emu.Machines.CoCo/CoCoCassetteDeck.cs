using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.CoCo;

public sealed record CoCoCassetteState(byte[] Data, int BitIndex, long Phase, bool Playing, int SampleRate = 0);

/// <summary>CoCo cassette FSK: one 1200 Hz cycle for zero, one 2400 Hz cycle for one.</summary>
public sealed class CoCoCassetteDeck
{
    private byte[] _data = [];
    private int _bitIndex;
    private long _phase;
    private int _sampleRate;

    public bool Playing { get; private set; }
    public bool HasTape => _data.Length != 0;
    public bool InputHigh { get; private set; }

    public bool Load(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return false;
        _data = data.ToArray();
        _sampleRate = 0;
        Rewind();
        Playing = true;
        return true;
    }

    public bool LoadWave(ReadOnlySpan<byte> wave)
    {
        if (wave.Length < 12 || !wave[..4].SequenceEqual("RIFF"u8) || !wave.Slice(8, 4).SequenceEqual("WAVE"u8)) return false;
        int rate = 0, channels = 0, bits = 0;
        ReadOnlySpan<byte> samples = default;
        for (int pos = 12; pos <= wave.Length - 8;)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wave.Slice(pos + 4, 4));
            if (size > wave.Length - pos - 8) return false;
            ReadOnlySpan<byte> chunk = wave.Slice(pos + 8, (int)size);
            if (wave.Slice(pos, 4).SequenceEqual("fmt "u8))
            {
                if (chunk.Length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1) return false;
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            if (wave.Slice(pos, 4).SequenceEqual("data"u8)) samples = chunk;
            pos += 8 + (int)size + ((int)size & 1);
        }
        if (rate <= 0 || channels is not (1 or 2) || bits is not (8 or 16) || samples.IsEmpty) return false;
        int stride = channels * (bits / 8);
        if (samples.Length % stride != 0) return false;
        byte[] levels = new byte[samples.Length / stride];
        for (int i = 0; i < levels.Length; i++)
        {
            int sum = 0;
            for (int channel = 0; channel < channels; channel++)
            {
                int offset = i * stride + channel * (bits / 8);
                sum += bits == 8 ? samples[offset] - 128 : BinaryPrimitives.ReadInt16LittleEndian(samples[offset..]);
            }
            levels[i] = sum >= 0 ? (byte)1 : (byte)0;
        }
        _data = levels;
        _sampleRate = rate;
        Rewind();
        Playing = true;
        return true;
    }

    public bool Control(string action)
    {
        if (!HasTape) return false;
        switch (action.ToLowerInvariant())
        {
            case "play": Playing = true; break;
            case "stop": Playing = false; InputHigh = false; break;
            case "rewind": Rewind(); break;
            case "eject": _data = []; Rewind(); break;
            default: return false;
        }
        return true;
    }

    public void Advance(long cycles, bool motorOn)
    {
        if (!Playing || !motorOn) { InputHigh = false; return; }
        if (_sampleRate > 0)
        {
            _phase += cycles * _sampleRate;
            _bitIndex += (int)(_phase / CoCoBus.ClockHz);
            _phase %= CoCoBus.ClockHz;
            if (_bitIndex >= _data.Length) { Playing = false; InputHigh = false; return; }
            InputHigh = _data[_bitIndex] != 0;
            return;
        }
        _phase += cycles * 2400;
        while (_bitIndex < _data.Length * 8)
        {
            bool bit = (_data[_bitIndex >> 3] & (1 << (_bitIndex & 7))) != 0;
            long duration = CoCoBus.ClockHz * (bit ? 1L : 2L);
            if (_phase < duration)
            {
                InputHigh = _phase * 2 < duration;
                return;
            }
            _phase -= duration;
            if (++_bitIndex >= _data.Length * 8)
            {
                Playing = false;
                InputHigh = false;
                return;
            }
        }
        if (_bitIndex >= _data.Length * 8) { InputHigh = false; return; }
        InputHigh = false;
    }

    public CoCoCassetteState Capture() => new((byte[])_data.Clone(), _bitIndex, _phase, Playing, _sampleRate);

    public void Restore(CoCoCassetteState state)
    {
        _data = (byte[])state.Data.Clone();
        _bitIndex = state.BitIndex;
        _phase = state.Phase;
        Playing = state.Playing;
        _sampleRate = state.SampleRate;
        InputHigh = false;
        Advance(0, true);
    }

    private void Rewind() { _bitIndex = 0; _phase = 0; Playing = false; InputHigh = false; }
}
