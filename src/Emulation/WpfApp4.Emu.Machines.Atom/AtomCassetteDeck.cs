using System.Buffers.Binary;
using System.IO.Compression;

namespace WpfApp4.Emu.Machines.Atom;

public sealed record AtomCassetteState(byte[] Data, bool Wav, int Index, long Remaining, bool Level, bool Playing, bool Uef = false);

// CUTS uses 1200 Hz for zero and 2400 Hz for one at 300 baud.
public sealed class AtomCassetteDeck
{
    private int[] _edges = [];
    private int _index;
    private long _remaining;
    private byte[] _data = [];
    private bool _wav;
    private bool _uef;
    public bool Playing { get; private set; }
    public bool Level { get; private set; }

    public void Load(ReadOnlySpan<byte> data, bool wav, bool uef = false)
    {
        List<int> edges = [];
        if (data.IsEmpty) throw new InvalidDataException("Empty tape image.");
        if (uef)
        {
            ReadUef(data, edges);
        }
        else if (wav)
        {
            if (data.Length < 44 || !data[..4].SequenceEqual("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
                throw new InvalidDataException("Invalid WAV header.");
            int rate = 0, channels = 0, bits = 0, format = 0;
            bool foundSamples = false;
            for (int p = 12; p + 8 <= data.Length;)
            {
                int size = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(p + 4, 4));
                if (size < 0 || size > data.Length - p - 8) throw new InvalidDataException("Invalid WAV chunk.");
                var chunk = data.Slice(p + 8, size);
                if (data.Slice(p, 4).SequenceEqual("fmt "u8) && size >= 16)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                    rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                    bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
                }
                else if (data.Slice(p, 4).SequenceEqual("data"u8))
                {
                    foundSamples = true;
                    if (format != 1 || channels != 1 || bits is not (8 or 16) || rate <= 0)
                        throw new InvalidDataException("Expected mono 8-bit or 16-bit PCM WAV.");
                    int stride = bits / 8;
                    bool previous = false;
                    int last = 0;
                    for (int i = 0; i + stride <= chunk.Length; i += stride)
                    {
                        bool high = bits == 8 ? chunk[i] >= 128 : BinaryPrimitives.ReadInt16LittleEndian(chunk[i..]) >= 0;
                        int cycle = (int)((long)(i / stride) * AtomBus.ClockHz / rate);
                        if (high != previous) { edges.Add(Math.Max(1, cycle - last)); last = cycle; previous = high; }
                    }
                    break;
                }
                p += 8 + size + (size & 1);
            }
            if (!foundSamples) throw new InvalidDataException("WAV data chunk missing.");
        }
        else
        {
            void Bit(bool one)
            {
                int halves = one ? 16 : 8;
                for (int i = 0; i < halves; i++)
                    edges.Add((int)((long)(i + 1) * AtomBus.ClockHz / (300 * halves) - (long)i * AtomBus.ClockHz / (300 * halves)));
            }
            void LeadTone(int cycles)
            {
                for (int i = 0; i < cycles * 2; i++)
                    edges.Add((int)((long)(i + 1) * AtomBus.ClockHz / 4800 - (long)i * AtomBus.ClockHz / 4800));
            }
            void Frame(byte value)
            {
                Bit(false);
                for (int bit = 0; bit < 8; bit++) Bit((value & (1 << bit)) != 0);
                Bit(true);
            }
            byte[][] blocks = AtomTapConverter.EncodeBlocks(data);
            for (int block = 0; block < blocks.Length; block++)
            {
                LeadTone(block == 0 ? 9600 : 4800);
                byte[] bytes = blocks[block];
                int dataStart = Array.IndexOf(bytes, (byte)0x0D, 4) + 1 + 8;
                for (int i = 0; i < dataStart; i++) Frame(bytes[i]);
                LeadTone(1200);
                for (int i = dataStart; i < bytes.Length; i++) Frame(bytes[i]);
            }
        }
        _edges = [.. edges];
        _data = data.ToArray();
        _wav = wav;
        _uef = uef;
        Rewind();
    }

    private static void ReadUef(ReadOnlySpan<byte> data, List<int> edges)
    {
        byte[] bytes = data.ToArray();
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using MemoryStream input = new(bytes);
            using GZipStream gzip = new(input, CompressionMode.Decompress);
            using MemoryStream output = new();
            byte[] buffer = new byte[8192];
            int count;
            while ((count = gzip.Read(buffer)) != 0)
            {
                if (output.Length + count > 4 * 1024 * 1024) throw new InvalidDataException("UEF image too large.");
                output.Write(buffer, 0, count);
            }
            bytes = output.ToArray();
        }
        if (bytes.Length < 12 || !bytes.AsSpan(0, 10).SequenceEqual("UEF File!\0"u8) || bytes[11] != 0)
            throw new InvalidDataException("Invalid UEF header.");
        static void Tone(List<int> output, int frequency, int cycles)
        {
            for (int i = 0; i < cycles * 2; i++)
                output.Add((int)((long)(i + 1) * AtomBus.ClockHz / (frequency * 2) - (long)i * AtomBus.ClockHz / (frequency * 2)));
        }
        static void Bit(List<int> output, bool bit) => Tone(output, bit ? 2400 : 1200, bit ? 8 : 4);
        static void Frame(List<int> output, byte value)
        {
            Bit(output, false);
            for (int bit = 0; bit < 8; bit++) Bit(output, (value & (1 << bit)) != 0);
            Bit(output, true);
        }
        int baud = 1200;
        for (int pos = 12; pos < bytes.Length;)
        {
            if (bytes.Length - pos < 6) throw new InvalidDataException("Truncated UEF chunk.");
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos));
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos + 2));
            pos += 6;
            if (length < 0 || length > bytes.Length - pos) throw new InvalidDataException("Invalid UEF chunk length.");
            ReadOnlySpan<byte> chunk = bytes.AsSpan(pos, length);
            switch (id)
            {
                case 0x0100:
                    if (baud != 300) throw new InvalidDataException("Atom requires 300 baud UEF data.");
                    foreach (byte value in chunk) Frame(edges, value);
                    break;
                case 0x0110 when length == 2:
                    Tone(edges, 2400, BinaryPrimitives.ReadUInt16LittleEndian(chunk));
                    break;
                case 0x0112 when length == 2:
                    // A gap has no transitions. Two equal half-periods preserve polarity.
                    int gap = BinaryPrimitives.ReadUInt16LittleEndian(chunk) * (AtomBus.ClockHz / 1200);
                    if (gap > 1) { edges.Add(gap / 2); edges.Add(gap - gap / 2); }
                    break;
                case 0x0111 when length == 4:
                    if (baud != 300) throw new InvalidDataException("Atom requires 300 baud UEF data.");
                    Tone(edges, 2400, BinaryPrimitives.ReadUInt16LittleEndian(chunk));
                    Frame(edges, 0xAA);
                    Tone(edges, 2400, BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]));
                    break;
                case 0x0117 when length == 2:
                    baud = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                    break;
                case 0x0102 or 0x0104 or 0x0110 or 0x0111 or 0x0112 or 0x0114 or 0x0116 or 0x0117:
                    throw new InvalidDataException($"Unsupported UEF chunk {id:X4}.");
                case 0x0113:
                    if (length != 4 || BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(chunk)) != 1200f)
                        throw new InvalidDataException("Unsupported UEF base frequency.");
                    break;
            }
            pos += length;
        }
        if (edges.Count == 0) throw new InvalidDataException("Empty UEF tape.");
    }

    public AtomCassetteState Capture() => new(_data, _wav, _index, _remaining, Level, Playing, _uef);

    public void Restore(AtomCassetteState state)
    {
        if (state.Data.Length == 0) { _edges = []; _data = []; Rewind(); return; }
        Load(state.Data, state.Wav, state.Uef);
        if (state.Index < 0 || state.Index > _edges.Length) throw new InvalidDataException("Invalid tape position.");
        _index = state.Index;
        _remaining = state.Remaining;
        Level = state.Level;
        Playing = state.Playing && _index < _edges.Length;
    }

    public void Play() => Playing = _edges.Length > 0 && _index < _edges.Length;
    public void Stop() => Playing = false;
    public void Rewind() { _index = 0; _remaining = _edges.Length == 0 ? 0 : _edges[0]; Level = false; Playing = false; }
    public void Advance(long cycles)
    {
        if (!Playing) return;
        while (cycles >= _remaining && _index < _edges.Length)
        {
            cycles -= _remaining;
            Level = !Level;
            if (++_index == _edges.Length) { Playing = false; return; }
            _remaining = _edges[_index];
        }
        _remaining -= cycles;
    }
}
