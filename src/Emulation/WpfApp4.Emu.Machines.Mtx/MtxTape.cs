using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxTapeSnapshot(int Position, long Remaining, int Preamble, int Bit, bool Half, bool Motor, bool Playing, bool Output);

/// <summary>MTX byte images and CAS files containing little-endian pulse intervals in Z80 clocks.</summary>
public sealed class MtxTape
{
    private const int Zero = 0x348, One = 0x690;
    private readonly byte[] _image;
    private readonly bool _cas;
    private readonly long[]? _waveEdges;
    private int _position, _preamble = 1500, _bit;
    private long _remaining;
    private bool _half, _motor, _output;
    public bool Playing { get; set; } = true;
    public MtxTape(byte[] image, bool cas, bool wav = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length == 0 || (cas && (image.Length & 1) != 0)) throw new InvalidDataException("Invalid MTX tape image.");
        // MTX files omit the two unused bytes of the 20-byte name block.
        _image = !cas && !wav && image.Length >= 18 && image[0] == 0xff
            ? [.. image.AsSpan(0, 18), 0, 0, .. image.AsSpan(18)]
            : (byte[])image.Clone();
        _cas = cas;
        if (wav)
        {
            _waveEdges = ReadWave(image);
            Rewind();
        }
    }
    public void SetMotor(bool on)
    {
        if (on && !_motor && !_cas && _waveEdges is null)
        {
            _preamble = 1500;
            _bit = 0;
            _half = false;
            _remaining = 0;
        }
        _motor = on;
    }
    public void ResetMotor() => SetMotor(false);
    public void WriteSignal(bool value) => _output = value;
    public bool Output => _output;
    public void Rewind()
    {
        _position = _bit = 0; _preamble = 1500; _remaining = _waveEdges is { Length: > 0 } edges ? edges[0] : 0; _half = false;
    }
    public void Advance(long cycles, Action pulse)
    {
        if (!_motor || !Playing) return;
        while (cycles >= _remaining)
        {
            cycles -= _remaining;
            if (_waveEdges is { } edges)
            {
                if (_position >= edges.Length) { Playing = false; return; }
                pulse();
                int previous = _position++;
                _remaining = _position < edges.Length ? edges[_position] - edges[previous] : 1;
            }
            else if (_cas)
            {
                if (_position >= _image.Length) { Playing = false; return; }
                pulse();
                _remaining = BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan(_position, 2));
                _position += 2;
            }
            else
            {
                if (_position >= _image.Length) { pulse(); Playing = false; return; }
                pulse();
                if (_preamble > 0) _remaining = --_preamble == 0 ? One : Zero;
                else
                {
                    _remaining = (_image[_position] & (1 << _bit)) != 0 ? One : Zero;
                    if (_half && ++_bit == 8) { _bit = 0; _position++; }
                    _half = !_half;
                }
            }
        }
        _remaining -= cycles;
    }

    private static long[] ReadWave(ReadOnlySpan<byte> wave)
    {
        if (wave.Length < 12 || !wave[..4].SequenceEqual("RIFF"u8) || !wave.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Invalid WAV header.");
        int rate = 0, channels = 0, bits = 0, format = 0;
        for (int pos = 12; pos <= wave.Length - 8;)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(wave.Slice(pos + 4, 4));
            if (size < 0 || size > wave.Length - pos - 8) throw new InvalidDataException("Invalid WAV chunk.");
            ReadOnlySpan<byte> chunk = wave.Slice(pos + 8, size);
            if (wave.Slice(pos, 4).SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            else if (wave.Slice(pos, 4).SequenceEqual("data"u8))
            {
                if (format != 1 || channels is not (1 or 2) || bits is not (8 or 16) || rate <= 0)
                    throw new InvalidDataException("Expected 8-bit or 16-bit PCM WAV.");
                List<long> edges = [];
                int stride = channels * (bits / 8);
                bool previous = false;
                for (int i = 0; i <= chunk.Length - stride; i += stride)
                {
                    int sum = 0;
                    for (int channel = 0; channel < channels; channel++)
                    {
                        int offset = i + channel * (bits / 8);
                        sum += bits == 8 ? chunk[offset] - 128 : BinaryPrimitives.ReadInt16LittleEndian(chunk[offset..]);
                    }
                    bool high = sum >= 0;
                    if (high != previous)
                    {
                        edges.Add(Math.Max(1, (long)(i / stride) * MtxBus.ClockHz / rate));
                        previous = high;
                    }
                }
                if (edges.Count == 0) throw new InvalidDataException("WAV contains no signal transitions.");
                return [.. edges];
            }
            pos += 8 + size + (size & 1);
        }
        throw new InvalidDataException("WAV data chunk missing.");
    }
    public MtxTapeSnapshot Capture() => new(_position, _remaining, _preamble, _bit, _half, _motor, Playing, _output);
    public void Restore(MtxTapeSnapshot state)
    {
        _position = state.Position; _remaining = state.Remaining; _preamble = state.Preamble; _bit = state.Bit;
        _half = state.Half; _motor = state.Motor; Playing = state.Playing; _output = state.Output;
    }
}
