using System.Buffers.Binary;
using System.IO.Compression;

namespace WpfApp4.Emu.Machines.BbcMicro;

/// <summary>Timed BBC cassette stream. Carrier and gaps occupy time without delivering bytes.</summary>
public sealed class BbcUefTape
{
    private readonly List<(byte? Data, long Cycles, bool Carrier)> _segments = [];
    private int _index;
    private long _remaining;

    public bool Playing { get; set; }
    public int Position => _index;
    public long Remaining => _remaining;
    // Keep the pilot visible until the first following byte has finished arriving.
    public bool IsCarrier => Playing && _index < _segments.Count &&
        (_segments[_index].Carrier || (_index > 0 && _segments[_index - 1].Carrier && _segments[_index].Data.HasValue));

    public static BbcUefTape Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length >= 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
        {
            using MemoryStream input = new(bytes);
            using GZipStream gzip = new(input, CompressionMode.Decompress);
            using MemoryStream output = new();
            gzip.CopyTo(output);
            bytes = output.ToArray();
        }
        if (bytes.Length < 12 || !bytes.AsSpan(0, 10).SequenceEqual("UEF File!\0"u8))
            throw new InvalidDataException("Invalid UEF header.");
        BbcUefTape tape = new();
        int pos = 12;
        const long bitCycles = BbcMicroBus.ClockHz / 1200;
        while (pos < bytes.Length)
        {
            if (bytes.Length - pos < 6) throw new InvalidDataException("Truncated UEF chunk.");
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos));
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 2));
            pos += 6;
            if (size > bytes.Length - pos) throw new InvalidDataException("Truncated UEF chunk.");
            ReadOnlySpan<byte> chunk = bytes.AsSpan(pos, (int)size);
            pos += (int)size;
            switch (id)
            {
                case 0x0100:
                    foreach (byte value in chunk) tape._segments.Add((value, bitCycles * 10, false));
                    break;
                case 0x0104:
                    if (chunk.Length < 3 || chunk[0] != 8 || chunk[1] != (byte)'N' || chunk[2] != 1)
                        throw new NotSupportedException("Only 8N1 defined UEF data is supported.");
                    foreach (byte value in chunk[3..]) tape._segments.Add((value, bitCycles * 10, false));
                    break;
                case 0x0111:
                    if (chunk.Length != 4) throw new InvalidDataException("Invalid UEF carrier chunk.");
                    int before = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                    int after = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                    if (before > 0) tape._segments.Add((null, before * bitCycles, true));
                    tape._segments.Add((0xaa, bitCycles * 10, false));
                    if (after > 0) tape._segments.Add((null, after * bitCycles, true));
                    break;
                case 0x0110:
                case 0x0112:
                    if (chunk.Length != 2) throw new InvalidDataException("Invalid UEF timing chunk.");
                    int count = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                    if (count > 0) tape._segments.Add((null, id == 0x0110 ? count * bitCycles : count * BbcMicroBus.ClockHz / 1200, id == 0x0110));
                    break;
                case 0x0000:
                    break;
                default:
                    throw new NotSupportedException($"Unsupported UEF chunk {id:X4}.");
            }
        }
        tape.Rewind();
        return tape;
    }

    public void Rewind()
    {
        _index = 0;
        _remaining = _segments.Count == 0 ? 0 : _segments[0].Cycles;
    }

    public void Restore(int index, long remaining, bool playing)
    {
        if (index < 0 || index > _segments.Count || remaining < 0) throw new ArgumentOutOfRangeException(nameof(index));
        _index = index;
        _remaining = remaining;
        Playing = playing;
    }

    public void Advance(long cycles, Action<byte> receive, Action carrierEnded)
    {
        while (Playing && _index < _segments.Count && cycles >= _remaining)
        {
            cycles -= _remaining;
            if (_segments[_index].Data is { } data) receive(data);
            else if (_segments[_index].Carrier) carrierEnded();
            _index++;
            _remaining = _index < _segments.Count ? _segments[_index].Cycles : 0;
        }
        if (_index == _segments.Count) Playing = false;
        else if (Playing) _remaining -= cycles;
    }
}
