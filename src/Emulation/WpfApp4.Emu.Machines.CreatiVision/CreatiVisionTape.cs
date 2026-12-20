using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed record CreatiVisionTapeSnapshot(byte[] Levels, int SampleRate, long Position, bool Playing);

public sealed class CreatiVisionTape
{
    private readonly byte[] _levels;
    private readonly int _sampleRate;
    private long _position;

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
                for (int frame = 0; frame < _levels.Length; frame++)
                {
                    int offset = frame * stride;
                    // The first track carries data. The optional second track carries music.
                    int sample = bits == 8 ? (chunk[offset] - 128) * 256 : BinaryPrimitives.ReadInt16LittleEndian(chunk[offset..]);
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
        Playing = snapshot.Playing;
    }

    public bool Playing { get; set; }
    public byte Input => Playing && _position < End ? _levels[_position / CreatiVisionBus.ClockHz] : (byte)0x80;
    private long End => (long)_levels.Length * CreatiVisionBus.ClockHz;

    public void Rewind() => _position = 0;

    public void Advance(long cycles)
    {
        if (!Playing) return;

        _position += Math.Min(cycles, (End - _position + _sampleRate - 1) / _sampleRate) * _sampleRate;
        if (_position >= End)
        {
            _position = End;
            Playing = false;
        }
    }

    public CreatiVisionTapeSnapshot Capture() => new((byte[])_levels.Clone(), _sampleRate, _position, Playing);

    public static CreatiVisionTape Restore(CreatiVisionTapeSnapshot snapshot)
    {
        if (snapshot.Levels is not { Length: > 0 } || snapshot.SampleRate <= 0 || snapshot.Position < 0 ||
            snapshot.Position > (long)snapshot.Levels.Length * CreatiVisionBus.ClockHz)
            throw new InvalidDataException("Invalid CreatiVision tape state.");

        return new CreatiVisionTape(snapshot);
    }
}
