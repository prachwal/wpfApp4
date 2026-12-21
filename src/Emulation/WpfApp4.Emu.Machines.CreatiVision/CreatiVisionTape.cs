using System.Buffers.Binary;
using WpfApp4.Emu.Devices.TexasInstruments;

namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed record CreatiVisionTapeSnapshot(byte[] Levels, int SampleRate, long Position, bool Playing,
    short[]? Audio = null, long AudioPhase = 0);

public sealed class CreatiVisionTape
{
    private readonly byte[] _levels;
    private readonly int _sampleRate;
    private long _position;
    private readonly short[]? _audio;
    private readonly short[] _audioBuffer = new short[16384];
    private readonly Lock _audioLock = new();
    private int _audioRead, _audioCount;
    private long _audioPhase;

    public CreatiVisionTape(ReadOnlySpan<byte> wave)
    {
        if (wave.Length < 12 || !wave[..4].SequenceEqual("RIFF"u8) || !wave.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Invalid WAV header.");

        int format = 0, channels = 0, bits = 0;
        for (int position = 12; position <= wave.Length - 8;)
        {
            ReadOnlySpan<byte> header = wave[position..];
            int length = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
            if (length < 0 || length > header.Length - 8 || (length == header.Length - 8 && (length & 1) != 0))
                throw new InvalidDataException("Invalid WAV chunk.");

            ReadOnlySpan<byte> chunk = header.Slice(8, length);
            if (header[..4].SequenceEqual("fmt "u8) && length >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                _sampleRate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            else if (header[..4].SequenceEqual("data"u8))
            {
                if (format != 1 || channels is not (1 or 2) || bits is not (8 or 16) || _sampleRate <= 0)
                    throw new InvalidDataException("Expected 8-bit or 16-bit PCM WAV.");

                int stride = channels * (bits / 8);
                if (chunk.IsEmpty || chunk.Length % stride != 0)
                    throw new InvalidDataException("Invalid WAV sample data.");

                _levels = new byte[chunk.Length / stride];
                if (channels == 2) _audio = new short[_levels.Length];
                for (int frame = 0; frame < _levels.Length; frame++)
                {
                    int offset = frame * stride;
                    // The first track carries data. The optional second track carries music.
                    int sample = bits == 8 ? (chunk[offset] - 128) * 256 : BinaryPrimitives.ReadInt16LittleEndian(chunk[offset..]);
                    if (_audio is not null)
                    {
                        int right = offset + bits / 8;
                        _audio[frame] = (short)(bits == 8 ? (chunk[right] - 128) * 256 : BinaryPrimitives.ReadInt16LittleEndian(chunk[right..]));
                    }
                    // MAME's CreatiVision comparator threshold is -0.1469 of full scale.
                    _levels[frame] = sample >= -4813 ? (byte)0x80 : (byte)0;
                }
                return;
            }
            position += 8 + length + (length & 1);
        }
        throw new InvalidDataException("WAV data chunk missing.");
    }

    private CreatiVisionTape(CreatiVisionTapeSnapshot snapshot)
    {
        _levels = (byte[])snapshot.Levels.Clone();
        _sampleRate = snapshot.SampleRate;
        _position = snapshot.Position;
        _audio = snapshot.Audio is null ? null : (short[])snapshot.Audio.Clone();
        _audioPhase = snapshot.AudioPhase;
        Playing = snapshot.Playing;
    }

    private bool _playing;
    public bool Playing
    {
        get => _playing;
        set
        {
            _playing = value;
            if (!value)
                lock (_audioLock) _audioRead = _audioCount = 0;
        }
    }
    public byte Input => Playing && _position < End ? _levels[_position / CreatiVisionBus.ClockHz] : (byte)0x80;
    private long End => (long)_levels.Length * CreatiVisionBus.ClockHz;

    public void Rewind()
    {
        _position = _audioPhase = 0;
        lock (_audioLock) _audioRead = _audioCount = 0;
    }

    public int ReadAudio(Span<short> destination, bool motorOn)
    {
        lock (_audioLock)
        {
            if (!motorOn) { _audioRead = _audioCount = 0; return 0; }
            int count = Math.Min(destination.Length, _audioCount);
            for (int i = 0; i < count; i++) destination[i] = _audioBuffer[(_audioRead + i) & 16383];
            _audioRead = (_audioRead + count) & 16383;
            _audioCount -= count;
            return count;
        }
    }

    private void WriteAudio(short sample)
    {
        lock (_audioLock)
        {
            if (_audioCount == _audioBuffer.Length)
            {
                _audioRead = (_audioRead + 1) & 16383;
                _audioCount--;
            }
            _audioBuffer[(_audioRead + _audioCount++) & 16383] = sample;
        }
    }

    // perf-reviewed 2026-12-20: idle bus Release, 1M Advance(4), best of 5: 41.6 -> 35.0 ms (noisy), 40 -> 40 B.
    public void Advance(long cycles)
    {
        if (!Playing) return;

        if (_audio is not null)
        {
            long remaining = Math.Min(cycles, (End - _position + _sampleRate - 1) / _sampleRate);
            long offset = 0;
            while (remaining > 0)
            {
                long step = (CreatiVisionBus.ClockHz - _audioPhase + Sn76489Psg.SampleRate - 1) / Sn76489Psg.SampleRate;
                if (step > remaining) { _audioPhase += remaining * Sn76489Psg.SampleRate; break; }
                remaining -= step;
                offset += step;
                _audioPhase += step * Sn76489Psg.SampleRate - CreatiVisionBus.ClockHz;
                long index = (_position + offset * _sampleRate) / CreatiVisionBus.ClockHz;
                if (index < _audio.Length) WriteAudio(_audio[index]);
            }
        }
        _position += Math.Min(cycles, (End - _position + _sampleRate - 1) / _sampleRate) * _sampleRate;
        if (_position >= End)
        {
            _position = End;
            _playing = false;
        }
    }

    public CreatiVisionTapeSnapshot Capture() => new((byte[])_levels.Clone(), _sampleRate, _position, Playing,
        _audio is null ? null : (short[])_audio.Clone(), _audioPhase);

    public static CreatiVisionTape Restore(CreatiVisionTapeSnapshot snapshot)
    {
        if (snapshot.Levels is not { Length: > 0 } || snapshot.SampleRate <= 0 || snapshot.Position < 0 ||
            snapshot.Position > (long)snapshot.Levels.Length * CreatiVisionBus.ClockHz ||
            (snapshot.Audio is not null && snapshot.Audio.Length != snapshot.Levels.Length) ||
            snapshot.AudioPhase < 0 || snapshot.AudioPhase >= CreatiVisionBus.ClockHz)
            throw new InvalidDataException("Invalid CreatiVision tape state.");

        return new CreatiVisionTape(snapshot);
    }
}
