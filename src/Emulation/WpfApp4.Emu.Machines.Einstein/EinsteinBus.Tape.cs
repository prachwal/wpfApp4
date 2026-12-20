using System.Buffers.Binary;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Ay;

namespace WpfApp4.Emu.Machines.Einstein;

public sealed partial class EinsteinBus
{
    private byte[]? _tapeWave;
    private short[] _tapeSamples = [];
    private int _tapeRate;
    private long _tapeCycles;
    private long _tapeSamplePhase;
    private bool _tapePlaying;
    private readonly PcmRing _tapeAudio = new(Ay38910.SampleRateHz);

    public bool HasTape => _tapeWave is not null;
    public bool IsTapePlaying => _tapePlaying;

    private short TapeLevel => _tapePlaying && _tapeRate > 0 &&
        _tapeCycles * _tapeRate / ClockHz < _tapeSamples.Length
        ? _tapeSamples[(int)(_tapeCycles * _tapeRate / ClockHz)] : (short)0;

    public bool LoadTape(ReadOnlySpan<byte> wave)
    {
        if (!_extended256k) return false;
        if (wave.IsEmpty)
        {
            _tapeWave = null;
            _tapeSamples = [];
            _tapeRate = 0;
            _tapeCycles = 0;
            _tapePlaying = false;
            _tapeAudio.Clear();
            UpdateKeyboardInputs();
            return false;
        }
        if (wave.Length < 12 || !wave[..4].SequenceEqual("RIFF"u8) || !wave.Slice(8, 4).SequenceEqual("WAVE"u8))
            return false;
        int rate = 0, channels = 0, bits = 0;
        ReadOnlySpan<byte> data = [];
        for (int offset = 12; offset <= wave.Length - 8;)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wave[(offset + 4)..]);
            if (size > wave.Length - offset - 8) return false;
            ReadOnlySpan<byte> chunk = wave.Slice(offset + 8, (int)size);
            if (wave.Slice(offset, 4).SequenceEqual("fmt "u8))
            {
                if (chunk.Length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1) return false;
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            else if (wave.Slice(offset, 4).SequenceEqual("data"u8)) data = chunk;
            long next = (long)offset + 8 + size + (size & 1);
            if (next > wave.Length) break;
            offset = (int)next;
        }
        if (rate is < 1 or > 192_000 || channels is not (1 or 2) || bits is not (8 or 16)) return false;
        int frameSize = channels * (bits / 8);
        if (data.IsEmpty || data.Length % frameSize != 0) return false;
        short[] samples = new short[data.Length / frameSize];
        for (int i = 0; i < samples.Length; i++)
        {
            int sum = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int pos = i * frameSize + ch * (bits / 8);
                sum += bits == 8 ? (data[pos] - 128) << 8 : BinaryPrimitives.ReadInt16LittleEndian(data[pos..]);
            }
            samples[i] = (short)(sum / channels);
        }
        _tapeWave = wave.ToArray();
        _tapeSamples = samples;
        _tapeRate = rate;
        _tapeCycles = 0;
        _tapeSamplePhase = 0;
        _tapePlaying = false;
        _tapeAudio.Clear();
        UpdateKeyboardInputs();
        return true;
    }

    public bool TapeControl(string action)
    {
        if (string.Equals(action, "eject", StringComparison.OrdinalIgnoreCase) && _extended256k)
        {
            _ = LoadTape([]);
            return true;
        }
        if (!HasTape) return false;
        switch (action.ToLowerInvariant())
        {
            case "play": _tapePlaying = true; _tapeSamplePhase = 0; break;
            case "stop": _tapePlaying = false; _tapeAudio.Clear(); break;
            case "rewind": _tapeCycles = 0; _tapePlaying = false; _tapeAudio.Clear(); break;
            default: return false;
        }
        UpdateKeyboardInputs();
        return true;
    }

    // perf-reviewed 2026-12-20: Release, 1M Advance(4), best of 5, idle 256: 72.7 -> 60.1 ms, 40 -> 40 B (Stopwatch).
    private void AdvanceTape(long cycles)
    {
        if (!_tapePlaying) return;
        long start = _tapeCycles;
        long phase = _tapeSamplePhase;
        long remaining = cycles;
        while (remaining > 0)
        {
            long toSample = (ClockHz - phase + SampleRate - 1) / SampleRate;
            if (remaining < toSample)
            {
                phase += remaining * SampleRate;
                break;
            }
            remaining -= toSample;
            start += toSample;
            phase += toSample * SampleRate - ClockHz;
            long sampleIndex = _tapeRate > 0 ? start * _tapeRate / ClockHz : 0;
            _tapeAudio.Write(_tapePlaying && sampleIndex < _tapeSamples.Length ? _tapeSamples[(int)sampleIndex] : (short)0);
        }
        _tapeSamplePhase = phase;
        if (_tapePlaying)
        {
            _tapeCycles += cycles;
            if (_tapeCycles * _tapeRate / ClockHz >= _tapeSamples.Length) _tapePlaying = false;
        }
        Psg.PortBInput = (byte)((Psg.PortBInput & 0x7f) | (TapeLevel > 0 ? 0x80 : 0));
    }
}
