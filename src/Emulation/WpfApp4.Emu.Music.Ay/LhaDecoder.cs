using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Rozpakowywanie archiwów LHA/LZH z jednym plikiem (nagłówki poziomu 0, 1 i 2; metody -lh0-, -lh4-, -lh5-, -lh6-, -lh7-)
/// oraz surowych strumieni LH5 (dane VTX). Algorytm zgodny z ar002/LHA: bloki z drzewami Huffmana (kody kanoniczne) i okno przesuwne.
/// </summary>
public static class LhaDecoder
{
    private const int CharCodes = 510; // 256 literałów + 254 długości dopasowania (3…256)
    private const int CharBits = 9;
    private const int TreeCodes = 19;
    private const int TreeBits = 5;
    private const int Threshold = 3;
    private const int MaxOutputSize = 64 << 20;

    /// <summary>Czy dane zaczynają się nagłówkiem archiwum LHA (bez dekompresji, nie rzuca).</summary>
    public static bool IsArchive(ReadOnlySpan<byte> data) =>
        data.Length >= 22 && data[2] == '-' && data[3] == 'l' && (data[4] == 'h' || data[4] == 'z') && data[6] == '-' && data[20] <= 2;

    /// <summary>
    /// Rozpakowuje pierwszy plik archiwum LHA. Zwraca false, gdy dane nie są archiwum LHA;
    /// dla uszkodzonego archiwum lub nieobsługiwanej metody rzuca <see cref="MusicFormatException"/>.
    /// </summary>
    public static bool TryExtract(ReadOnlySpan<byte> archive, out byte[] data, out string fileName)
    {
        data = [];
        fileName = "";
        if (!IsArchive(archive)) return false;
        try
        {
            var method = Encoding.ASCII.GetString(archive.Slice(2, 5));
            var packedSize = BinaryPrimitives.ReadInt32LittleEndian(archive[7..]);
            var originalSize = BinaryPrimitives.ReadInt32LittleEndian(archive[11..]);
            var level = archive[20];
            int dataOffset;
            int? crc = null;
            switch (level)
            {
                case 0:
                case 1:
                {
                    var headerSize = archive[0];
                    var nameLength = archive[21];
                    fileName = Encoding.Latin1.GetString(archive.Slice(22, nameLength));
                    if (22 + nameLength + 2 <= headerSize + 2) crc = BinaryPrimitives.ReadUInt16LittleEndian(archive[(22 + nameLength)..]);
                    dataOffset = headerSize + 2;
                    if (level == 1)
                    {
                        var extended = ReadExtendedHeaders(archive, dataOffset, BinaryPrimitives.ReadUInt16LittleEndian(archive[headerSize..]), ref fileName, out var end);
                        packedSize -= extended;
                        dataOffset = end;
                    }

                    break;
                }

                default:
                {
                    var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(archive);
                    crc = BinaryPrimitives.ReadUInt16LittleEndian(archive[21..]);
                    ReadExtendedHeaders(archive, 26, BinaryPrimitives.ReadUInt16LittleEndian(archive[24..]), ref fileName, out _);
                    dataOffset = headerSize;
                    break;
                }
            }

            if (packedSize < 0 || originalSize < 0 || dataOffset + packedSize > archive.Length)
                throw new MusicFormatException("Archiwum LHA jest ucięte.");
            var packed = archive.Slice(dataOffset, packedSize);
            data = method switch
            {
                "-lh0-" or "-lz4-" => packed[..Math.Min(originalSize, packed.Length)].ToArray(),
                "-lh4-" => Decode(packed, originalSize, 12),
                "-lh5-" => Decode(packed, originalSize, 13),
                "-lh6-" => Decode(packed, originalSize, 15),
                "-lh7-" => Decode(packed, originalSize, 16),
                _ => throw new MusicFormatException($"Nieobsługiwana metoda kompresji LHA „{method}”."),
            };
            if (data.Length != originalSize) throw new MusicFormatException("Archiwum LHA jest ucięte.");
            if (crc is { } expected && Crc16(data) != expected) throw new MusicFormatException("Błędna suma kontrolna CRC rozpakowanego pliku LHA.");
            return true;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new MusicFormatException("Uszkodzony nagłówek archiwum LHA.", exception);
        }
    }

    /// <summary>Dekoduje surowy strumień -lh5- (bez nagłówka archiwum) do <paramref name="originalSize"/> bajtów.</summary>
    public static byte[] DecodeLh5(ReadOnlySpan<byte> packed, int originalSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(originalSize);
        return Decode(packed, originalSize, 13);
    }

    /// <summary>CRC-16 (wielomian 0xA001, odwrócony, start 0) używany przez LHA.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        var crc = 0;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
        }

        return (ushort)crc;
    }

    private static int ReadExtendedHeaders(ReadOnlySpan<byte> archive, int position, int nextSize, ref string fileName, out int end)
    {
        var total = 0;
        while (nextSize != 0)
        {
            if (nextSize < 3) throw new MusicFormatException("Uszkodzony rozszerzony nagłówek LHA.");
            var block = archive.Slice(position, nextSize);
            if (block[0] == 0x01) fileName = Encoding.Latin1.GetString(block[1..^2]);
            total += nextSize;
            position += nextSize;
            nextSize = BinaryPrimitives.ReadUInt16LittleEndian(block[^2..]);
        }

        end = position;
        return total;
    }

    private static byte[] Decode(ReadOnlySpan<byte> packed, int originalSize, int dictionaryBits)
    {
        if (originalSize > MaxOutputSize) throw new MusicFormatException("Dane LHA są za duże (ponad 64 MiB po rozpakowaniu).");
        var output = new byte[originalSize];
        var bits = new BitReader(packed);
        var positionCodes = dictionaryBits + 1;
        var positionBits = dictionaryBits >= 15 ? 5 : 4;
        var treeCode = new Huffman();
        var charCode = new Huffman();
        var positionCode = new Huffman();
        var treeLengths = new int[TreeCodes];
        var charLengths = new int[CharCodes];
        var positionLengths = new int[positionCodes];
        var blockSize = 0;
        var written = 0;
        while (written < originalSize)
        {
            if (blockSize == 0)
            {
                blockSize = bits.Read(16);
                ReadTreeLengths(bits, treeLengths, TreeBits, 3, treeCode);
                ReadCharLengths(bits, charLengths, treeCode, charCode);
                ReadTreeLengths(bits, positionLengths, positionBits, -1, positionCode);
            }

            blockSize--;
            var symbol = charCode.Decode(bits);
            if (symbol < 256)
            {
                output[written++] = (byte)symbol;
                continue;
            }

            var length = symbol - 256 + Threshold;
            var distance = positionCode.Decode(bits);
            if (distance != 0) distance = (1 << (distance - 1)) + bits.Read(distance - 1);
            var from = written - distance - 1;
            if (from < 0) throw new MusicFormatException("Uszkodzone dane LH5: odwołanie przed początek danych.");
            for (var i = 0; i < length && written < originalSize; i++) output[written++] = output[from + i];
        }

        return output;
    }

    // Długości kodów drzewa pomocniczego (i pozycji): 3 bity albo 7 + jedynki zakończone zerem; po indeksie specialIndex 2 bity = liczba zer.
    private static void ReadTreeLengths(BitReader bits, int[] lengths, int countBits, int specialIndex, Huffman code)
    {
        Array.Clear(lengths);
        var count = bits.Read(countBits);
        if (count == 0)
        {
            code.SetSingle(bits.Read(countBits), lengths.Length);
            return;
        }

        if (count > lengths.Length) throw new MusicFormatException("Uszkodzone dane LH5: za długa tablica kodów.");
        var i = 0;
        while (i < count)
        {
            var length = bits.Read(3);
            if (length == 7)
            {
                while (bits.Read(1) == 1)
                {
                    if (++length > 16) throw new MusicFormatException("Uszkodzone dane LH5: za długi kod.");
                }
            }

            lengths[i++] = length;
            if (i == specialIndex)
            {
                for (var zeros = bits.Read(2); zeros > 0 && i < lengths.Length; zeros--) lengths[i++] = 0;
            }
        }

        code.Build(lengths);
    }

    private static void ReadCharLengths(BitReader bits, int[] lengths, Huffman treeCode, Huffman charCode)
    {
        Array.Clear(lengths);
        var count = bits.Read(CharBits);
        if (count == 0)
        {
            charCode.SetSingle(bits.Read(CharBits), CharCodes);
            return;
        }

        if (count > CharCodes) throw new MusicFormatException("Uszkodzone dane LH5: za długa tablica kodów.");
        var i = 0;
        while (i < count)
        {
            var symbol = treeCode.Decode(bits);
            if (symbol > 2)
            {
                lengths[i++] = symbol - 2;
                continue;
            }

            var zeros = symbol switch { 0 => 1, 1 => bits.Read(4) + 3, _ => bits.Read(CharBits) + 20 };
            for (; zeros > 0 && i < CharCodes; zeros--) lengths[i++] = 0;
        }

        charCode.Build(lengths);
    }

    /// <summary>Kanoniczny kod Huffmana (jak make_table z ar002): krótsze kody pierwsze, w obrębie długości rosnąco po symbolu.</summary>
    private sealed class Huffman
    {
        private readonly int[] _counts = new int[17];
        private int[] _symbols = [];
        private int _single = -1;

        public void SetSingle(int symbol, int symbolCount)
        {
            if (symbol >= symbolCount) throw new MusicFormatException("Uszkodzone dane LH5: błędny symbol.");
            _single = symbol;
        }

        public void Build(int[] lengths)
        {
            _single = -1;
            Array.Clear(_counts);
            var used = 0;
            foreach (var length in lengths)
            {
                if (length > 16) throw new MusicFormatException("Uszkodzone dane LH5: za długi kod.");
                if (length > 0) { _counts[length]++; used++; }
            }

            _symbols = new int[used];
            var offsets = new int[17];
            for (var length = 1; length < 16; length++) offsets[length + 1] = offsets[length] + _counts[length];
            for (var symbol = 0; symbol < lengths.Length; symbol++)
            {
                if (lengths[symbol] > 0) _symbols[offsets[lengths[symbol]]++] = symbol;
            }
        }

        public int Decode(BitReader bits)
        {
            if (_single >= 0) return _single;
            int code = 0, first = 0, index = 0;
            for (var length = 1; length <= 16; length++)
            {
                code |= bits.Read(1);
                var count = _counts[length];
                if (code - first < count) return _symbols[index + code - first];
                index += count;
                first = (first + count) << 1;
                code <<= 1;
            }

            throw new MusicFormatException("Uszkodzone dane LH5: nieznany kod Huffmana.");
        }
    }

    /// <summary>Czytnik bitów od najstarszego; tuż za końcem danych zwraca zera (jak LHA), dalej zgłasza ucięte dane.</summary>
    private sealed class BitReader(ReadOnlySpan<byte> data)
    {
        private readonly byte[] _data = data.ToArray();
        private long _position;

        public int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++)
            {
                var index = (int)(_position >> 3);
                if (index >= _data.Length + 8) throw new MusicFormatException("Dane LH5 są ucięte.");
                var bit = index < _data.Length ? (_data[index] >> (7 - (int)(_position & 7))) & 1 : 0;
                value = (value << 1) | bit;
                _position++;
            }

            return value;
        }
    }
}
