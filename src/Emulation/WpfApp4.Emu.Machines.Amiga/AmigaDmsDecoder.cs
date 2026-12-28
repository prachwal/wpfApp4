using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Decodes Amiga Disk Masher System (.dms) archives into standard 901,120-byte ADF images.
/// Supports compression modes 0 (NOCOMP), 1 (SIMPLE / RLE), 2 (QUICK), 3 (MEDIUM), 4 (DEEP), 5 (HEAVY1), and 6 (HEAVY2).
/// </summary>
public static class AmigaDmsDecoder
{
    public const int FileHeaderBytes = 56;
    public const int TrackHeaderBytes = 20;
    public const int CylinderBytes = 2 * AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes; // 11,264
    private const int Cylinders = 80;
    private const int TextBufferSize = 16384;
    private const int TextMask = TextBufferSize - 1;
    private const int QuickMask = 255;

    private static readonly byte[] DCode = BuildDCode();
    private static readonly byte[] DLen = BuildDLen();

    public static bool IsDms(ReadOnlySpan<byte> data) =>
        data.Length >= FileHeaderBytes && data[0] == (byte)'D' && data[1] == (byte)'M' && data[2] == (byte)'S' && data[3] == (byte)'!';

    public static byte[] DecodeToAdf(ReadOnlySpan<byte> data)
    {
        if (!IsDms(data)) throw new InvalidDataException("Not a valid DMS archive.");

        ushort headerCrc = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(54, 2));
        if (headerCrc != Crc16(data.Slice(4, 50)))
            throw new InvalidDataException("DMS file header CRC mismatch.");

        uint genInfo = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4));
        if ((genInfo & 0x02) != 0)
            throw new NotSupportedException("Encrypted DMS images are not supported.");

        ushort diskType = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(42, 2));
        if (diskType == 2)
            throw new NotSupportedException("High-density DMS images are not supported.");

        byte[] adf = new byte[AmigaFloppy.ImageBytes];
        byte[] text = new byte[TextBufferSize];
        byte[] tmp = new byte[CylinderBytes];
        byte[] unpacked = new byte[CylinderBytes];
        int quickLoc = 251;
        int mediumLoc = 0x3FBE;
        int deepLoc = 0x3FC4;
        int heavyLoc = 0;
        int heavyLastOffset = 0;
        DeepHuffman? deepHuffman = null;
        HeavyHuffman? heavyHuffman = null;

        int offset = FileHeaderBytes;
        int trackBlocks = 0;
        while (offset < data.Length)
        {
            if (offset + TrackHeaderBytes > data.Length)
                throw new InvalidDataException("Truncated DMS track header.");

            ReadOnlySpan<byte> header = data.Slice(offset, TrackHeaderBytes);
            if (header[0] != (byte)'T' || header[1] != (byte)'R')
                throw new InvalidDataException($"Invalid DMS track header signature at offset {offset}.");

            ushort hcrc = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(18, 2));
            if (hcrc != Crc16(header.Slice(0, 18)))
                throw new InvalidDataException($"DMS track header CRC mismatch at offset {offset}.");

            ushort track = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(2, 2));
            ushort packLen = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(6, 2));
            ushort rleLen = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(8, 2));
            ushort unpkLen = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(10, 2));
            byte flags = header[12];
            byte cmode = header[13];
            ushort usum = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(14, 2));
            ushort dcrc = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(16, 2));

            offset += TrackHeaderBytes;
            if (offset + packLen > data.Length)
                throw new InvalidDataException($"Truncated DMS track {track} payload.");

            ReadOnlySpan<byte> packed = data.Slice(offset, packLen);
            offset += packLen;
            trackBlocks++;

            if (dcrc != Crc16(packed))
                throw new InvalidDataException($"DMS track {track} data CRC mismatch.");

            // Banner / FILEID.DIZ metadata track (-1) or DMS extra banner track (80 without cylinder size).
            if (track == 0xFFFF || (track == Cylinders && unpkLen != CylinderBytes))
                continue;

            if (track >= Cylinders)
                throw new InvalidDataException($"DMS track index {track} is out of 80-cylinder range.");
            if (unpkLen > CylinderBytes || rleLen > CylinderBytes)
                throw new InvalidDataException($"DMS track {track} length {unpkLen} exceeds {CylinderBytes} bytes.");

            if ((flags & 0x01) == 0)
            {
                Array.Clear(text);
                quickLoc = 251;
                mediumLoc = 0x3FBE;
                deepLoc = 0x3FC4;
                deepHuffman?.Reset();
                heavyLoc = 0;
                heavyLastOffset = 0;
            }

            Span<byte> dest = unpacked.AsSpan(0, unpkLen);
            switch (cmode)
            {
                case 0:
                    if (packLen != unpkLen)
                        throw new InvalidDataException($"DMS track {track} NOCOMP length mismatch ({packLen} vs {unpkLen}).");
                    packed.CopyTo(dest);
                    break;
                case 1:
                    UnpackRle(packed, dest);
                    break;
                case 2:
                    UnpackQuick(packed, tmp.AsSpan(0, rleLen), text, ref quickLoc);
                    FinishRle(tmp.AsSpan(0, rleLen), dest, rleLen != unpkLen);
                    break;
                case 3:
                    UnpackMedium(packed, tmp.AsSpan(0, rleLen), text, ref mediumLoc);
                    FinishRle(tmp.AsSpan(0, rleLen), dest, rleLen != unpkLen);
                    break;
                case 4:
                    deepHuffman ??= new DeepHuffman();
                    UnpackDeep(packed, tmp.AsSpan(0, rleLen), text, ref deepLoc, deepHuffman);
                    FinishRle(tmp.AsSpan(0, rleLen), dest, rleLen != unpkLen);
                    break;
                case 5:
                    heavyHuffman ??= new HeavyHuffman();
                    UnpackHeavy(packed, tmp.AsSpan(0, rleLen), text, ref heavyLoc, ref heavyLastOffset, heavyHuffman, flags, isHeavy2: false);
                    FinishRle(tmp.AsSpan(0, rleLen), dest, rleLen != unpkLen);
                    break;
                case 6:
                    heavyHuffman ??= new HeavyHuffman();
                    UnpackHeavy(packed, tmp.AsSpan(0, rleLen), text, ref heavyLoc, ref heavyLastOffset, heavyHuffman, flags, isHeavy2: true);
                    FinishRle(tmp.AsSpan(0, rleLen), dest, rleLen != unpkLen);
                    break;
                default:
                    throw new InvalidDataException($"Unsupported DMS compression mode {cmode}.");
            }

            if (usum != Checksum16(dest))
                throw new InvalidDataException($"DMS track {track} uncompressed checksum mismatch.");

            dest.CopyTo(adf.AsSpan(track * CylinderBytes, unpkLen));
        }

        if (trackBlocks == 0)
            throw new InvalidDataException("DMS archive contains no track blocks.");

        return adf;
    }

    /// <summary>CRC-16-IBM (reflected polynomial 0xA001, initial value 0) used by DMS headers and tracks.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }

    public static ushort Checksum16(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (int i = 0; i < data.Length; i++) sum += data[i];
        return (ushort)sum;
    }

    private static void FinishRle(ReadOnlySpan<byte> source, Span<byte> destination, bool rleApplied)
    {
        if (rleApplied) UnpackRle(source, destination);
        else source.CopyTo(destination);
    }

    private static void UnpackRle(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        int inPos = 0, outPos = 0;
        while (outPos < destination.Length)
        {
            if (inPos >= source.Length)
                throw new InvalidDataException("Truncated DMS RLE stream.");
            byte a = source[inPos++];
            if (a != 0x90)
            {
                destination[outPos++] = a;
                continue;
            }
            if (inPos >= source.Length)
                throw new InvalidDataException("Truncated DMS RLE escape.");
            byte b = source[inPos++];
            if (b == 0)
            {
                destination[outPos++] = 0x90;
                continue;
            }
            if (inPos >= source.Length)
                throw new InvalidDataException("Truncated DMS RLE run.");
            byte value = source[inPos++];
            int count = b;
            if (b == 0xFF)
            {
                if (inPos + 2 > source.Length)
                    throw new InvalidDataException("Truncated DMS RLE extended count.");
                count = (source[inPos] << 8) | source[inPos + 1];
                inPos += 2;
            }
            if (count == 0 || outPos + count > destination.Length)
                throw new InvalidDataException("Invalid DMS RLE run length.");
            destination.Slice(outPos, count).Fill(value);
            outPos += count;
        }
    }

    private static void UnpackQuick(ReadOnlySpan<byte> source, Span<byte> destination, byte[] text, ref int loc)
    {
        BitReader bits = new(source);
        int outPos = 0;
        while (outPos < destination.Length)
        {
            if (bits.ReadBits(1) != 0)
            {
                byte literal = (byte)bits.ReadBits(8);
                text[loc++ & QuickMask] = literal;
                destination[outPos++] = literal;
            }
            else
            {
                int len = bits.ReadBits(2) + 2;
                int offset = bits.ReadBits(8);
                int src = loc - offset - 1;
                while (len-- > 0 && outPos < destination.Length)
                {
                    byte b = text[src++ & QuickMask];
                    text[loc++ & QuickMask] = b;
                    destination[outPos++] = b;
                }
            }
        }
        loc = (loc + 5) & QuickMask;
    }

    private static void UnpackMedium(ReadOnlySpan<byte> source, Span<byte> destination, byte[] text, ref int loc)
    {
        BitReader bits = new(source);
        int outPos = 0;
        while (outPos < destination.Length)
        {
            if (bits.ReadBits(1) != 0)
            {
                byte literal = (byte)bits.ReadBits(8);
                text[loc++ & TextMask] = literal;
                destination[outPos++] = literal;
            }
            else
            {
                int c = bits.PeekBits(8);
                bits.DropBits(DLen[c]);
                int len = DCode[c] + 3;
                c = bits.PeekBits(8);
                bits.DropBits(DLen[c]);
                int dist = (DCode[c] << 8) | bits.ReadBits(8);
                int src = loc - dist - 1;
                while (len-- > 0 && outPos < destination.Length)
                {
                    byte b = text[src++ & TextMask];
                    text[loc++ & TextMask] = b;
                    destination[outPos++] = b;
                }
            }
        }
        loc = (loc + 66) & TextMask;
    }

    private static void UnpackDeep(ReadOnlySpan<byte> source, Span<byte> destination, byte[] text, ref int loc, DeepHuffman huff)
    {
        BitReader bits = new(source);
        int outPos = 0;
        while (outPos < destination.Length)
        {
            int c = huff.DecodeChar(ref bits);
            if (c < 256)
            {
                byte literal = (byte)c;
                text[loc++ & TextMask] = literal;
                destination[outPos++] = literal;
            }
            else
            {
                int len = c - 255 + 2;
                int dist = DeepHuffman.DecodePosition(ref bits);
                int src = loc - dist - 1;
                while (len-- > 0 && outPos < destination.Length)
                {
                    byte b = text[src++ & TextMask];
                    text[loc++ & TextMask] = b;
                    destination[outPos++] = b;
                }
            }
        }
        loc = (loc + 60) & TextMask;
    }

    private static void UnpackHeavy(
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        byte[] text,
        ref int loc,
        ref int lastOffset,
        HeavyHuffman huff,
        byte flags,
        bool isHeavy2)
    {
        int np = isHeavy2 ? 15 : 14;
        int mask = isHeavy2 ? 0x1FFF : 0x0FFF;
        BitReader bits = new(source);

        if ((flags & 0x02) != 0)
        {
            huff.ReadCharTree(ref bits);
            huff.ReadPosTree(ref bits, np);
        }

        int outPos = 0;
        while (outPos < destination.Length)
        {
            int c = huff.DecodeChar(ref bits);
            if (c < 256)
            {
                byte literal = (byte)c;
                text[loc++ & mask] = literal;
                destination[outPos++] = literal;
            }
            else
            {
                int len = c - 253;
                int dist = huff.DecodePosition(ref bits, np, ref lastOffset);
                int src = loc - dist - 1;
                while (len-- > 0 && outPos < destination.Length)
                {
                    byte b = text[src++ & mask];
                    text[loc++ & mask] = b;
                    destination[outPos++] = b;
                }
            }
        }
        loc &= mask;
    }

    private ref struct BitReader(ReadOnlySpan<byte> source)
    {
        private readonly ReadOnlySpan<byte> _source = source;
        private int _bytePos = 0;
        private uint _buffer = 0;
        private int _count = 0;
        private int _bitsConsumed = 0;

        public int PeekBits(int bits)
        {
            while (_count < bits)
            {
                byte next = _bytePos < _source.Length ? _source[_bytePos++] : (byte)0;
                _buffer = (_buffer << 8) | next;
                _count += 8;
            }
            return (int)((_buffer >> (_count - bits)) & ((1u << bits) - 1u));
        }

        public void DropBits(int bits)
        {
            _bitsConsumed += bits;
            if (_bitsConsumed > _source.Length * 8 + 7)
                throw new InvalidDataException("Truncated DMS bitstream.");
            _ = PeekBits(bits);
            _count -= bits;
            _buffer &= (1u << _count) - 1u;
        }

        public int ReadBits(int bits)
        {
            int value = PeekBits(bits);
            DropBits(bits);
            return value;
        }
    }

    // Dynamic adaptive Huffman tree (Okumura LZHUF: N_CHAR=314, T=627, R=626, MAX_FREQ=0x8000).
    private sealed class DeepHuffman
    {
        private const int Threshold = 2;
        private const int MaxMatch = 60;
        private const int NChar = 256 - Threshold + MaxMatch; // 314
        private const int TreeSize = NChar * 2 - 1; // 627
        private const int Root = TreeSize - 1; // 626
        private const int MaxFreq = 0x8000;

        private readonly ushort[] _freq = new ushort[TreeSize + 1];
        private readonly int[] _prnt = new int[TreeSize + NChar];
        private readonly int[] _son = new int[TreeSize];

        public DeepHuffman() => Reset();

        public void Reset()
        {
            int i, j;
            for (i = 0; i < NChar; i++)
            {
                _freq[i] = 1;
                _son[i] = i + TreeSize;
                _prnt[i + TreeSize] = i;
            }
            i = 0;
            j = NChar;
            while (j <= Root)
            {
                _freq[j] = (ushort)(_freq[i] + _freq[i + 1]);
                _son[j] = i;
                _prnt[i] = _prnt[i + 1] = j;
                i += 2;
                j++;
            }
            _freq[TreeSize] = 0xFFFF;
            _prnt[Root] = 0;
        }

        public int DecodeChar(ref BitReader bits)
        {
            int c = _son[Root];
            while (c < TreeSize)
                c = _son[c + bits.ReadBits(1)];
            c -= TreeSize;
            Update(c);
            return c;
        }

        public static int DecodePosition(ref BitReader bits)
        {
            int c = bits.PeekBits(8);
            bits.DropBits(DLen[c]);
            return (DCode[c] << 8) | bits.ReadBits(8);
        }

        private void Update(int c)
        {
            if (_freq[Root] == MaxFreq) Reconst();
            c = _prnt[c + TreeSize];
            do
            {
                ushort k = ++_freq[c];
                int l = c + 1;
                if (k > _freq[l])
                {
                    while (k > _freq[++l]) { }
                    l--;
                    _freq[c] = _freq[l];
                    _freq[l] = k;

                    int i = _son[c];
                    _prnt[i] = l;
                    if (i < TreeSize) _prnt[i + 1] = l;

                    int j = _son[l];
                    _son[l] = i;
                    _prnt[j] = c;
                    if (j < TreeSize) _prnt[j + 1] = c;
                    _son[c] = j;

                    c = l;
                }
            } while ((c = _prnt[c]) != 0);
        }

        private void Reconst()
        {
            int i, j = 0;
            for (i = 0; i < TreeSize; i++)
            {
                if (_son[i] >= TreeSize)
                {
                    _freq[j] = (ushort)((_freq[i] + 1) / 2);
                    _son[j] = _son[i];
                    j++;
                }
            }
            int k;
            for (i = 0, j = NChar; j < TreeSize; i += 2, j++)
            {
                k = i + 1;
                ushort f = _freq[j] = (ushort)(_freq[i] + _freq[k]);
                for (k = j - 1; f < _freq[k]; k--) { }
                k++;
                int l = j - k;
                Array.Copy(_freq, k, _freq, k + 1, l);
                _freq[k] = f;
                Array.Copy(_son, k, _son, k + 1, l);
                _son[k] = i;
            }
            for (i = 0; i < TreeSize; i++)
            {
                if ((k = _son[i]) >= TreeSize) _prnt[k] = i;
                else _prnt[k] = _prnt[k + 1] = i;
            }
        }
    }

    // Static canonical Huffman decoder for DMS HEAVY1 (np=14, 4 KiB window) and HEAVY2 (np=15, 8 KiB window).
    // Position symbol (np - 1) reuses the previous match offset without reading extra bits.
    private sealed class HeavyHuffman
    {
        private const int CharCount = 510;
        private const int MaxPosCount = 15;
        private const int MaxBits = 16;

        private readonly byte[] _charLens = new byte[CharCount];
        private readonly byte[] _posLens = new byte[MaxPosCount];
        private readonly CanonicalTable _charTable = new(CharCount);
        private readonly CanonicalTable _posTable = new(MaxPosCount);

        public void ReadCharTree(ref BitReader bits)
        {
            int n = bits.ReadBits(9);
            if (n == 0)
            {
                _charTable.SetSingle(bits.ReadBits(9));
                return;
            }
            if (n > CharCount)
                throw new InvalidDataException($"Invalid DMS HEAVY character table size {n}.");
            for (int i = 0; i < n; i++) _charLens[i] = (byte)bits.ReadBits(5);
            Array.Clear(_charLens, n, CharCount - n);
            _charTable.Build(_charLens, CharCount);
        }

        public void ReadPosTree(ref BitReader bits, int np)
        {
            int n = bits.ReadBits(5);
            if (n == 0)
            {
                _posTable.SetSingle(bits.ReadBits(5));
                return;
            }
            if (n > np)
                throw new InvalidDataException($"Invalid DMS HEAVY position table size {n}.");
            for (int i = 0; i < n; i++) _posLens[i] = (byte)bits.ReadBits(4);
            Array.Clear(_posLens, n, MaxPosCount - n);
            _posTable.Build(_posLens, np);
        }

        public int DecodeChar(ref BitReader bits) => _charTable.Decode(ref bits);

        public int DecodePosition(ref BitReader bits, int np, ref int lastOffset)
        {
            int j = _posTable.Decode(ref bits);
            if (j == np - 1)
                return lastOffset;
            int dist = j == 0 ? 0 : (1 << (j - 1)) | bits.ReadBits(j - 1);
            lastOffset = dist;
            return dist;
        }

        private sealed class CanonicalTable(int maxSymbols)
        {
            private readonly int[] _count = new int[MaxBits + 1];
            private readonly int[] _firstCode = new int[MaxBits + 1];
            private readonly int[] _firstSym = new int[MaxBits + 1];
            private readonly int[] _symbols = new int[maxSymbols];
            private int _maxLen;
            private bool _isSingle;
            private int _singleSymbol;

            public void SetSingle(int symbol)
            {
                _isSingle = true;
                _singleSymbol = symbol;
                _maxLen = 0;
            }

            public void Build(ReadOnlySpan<byte> lengths, int symbolCount)
            {
                _isSingle = false;
                Array.Clear(_count);
                int maxLen = 0;
                for (int i = 0; i < symbolCount; i++)
                {
                    int len = lengths[i];
                    if (len > MaxBits)
                        throw new InvalidDataException($"Invalid DMS HEAVY Huffman code length {len}.");
                    if (len > 0)
                    {
                        _count[len]++;
                        if (len > maxLen) maxLen = len;
                    }
                }
                _maxLen = maxLen;
                if (maxLen == 0)
                {
                    _isSingle = true;
                    _singleSymbol = 0;
                    return;
                }

                int code = 0;
                int offset = 0;
                for (int len = 1; len <= maxLen; len++)
                {
                    _firstCode[len] = code;
                    _firstSym[len] = offset;
                    offset += _count[len];
                    code = (code + _count[len]) << 1;
                }

                Span<int> nextSym = stackalloc int[MaxBits + 1];
                _firstSym.AsSpan().CopyTo(nextSym);
                for (int sym = 0; sym < symbolCount; sym++)
                {
                    int len = lengths[sym];
                    if (len > 0)
                        _symbols[nextSym[len]++] = sym;
                }
            }

            public int Decode(ref BitReader bits)
            {
                if (_isSingle) return _singleSymbol;
                int code = 0;
                for (int len = 1; len <= _maxLen; len++)
                {
                    code = (code << 1) | bits.ReadBits(1);
                    int index = code - _firstCode[len];
                    if (index >= 0 && index < _count[len])
                        return _symbols[_firstSym[len] + index];
                }
                throw new InvalidDataException("Invalid DMS HEAVY Huffman code.");
            }
        }
    }

    private static byte[] BuildDCode()
    {
        byte[] table = new byte[256];
        Fill(table, 0x00, 32, 0, 1);
        Fill(table, 0x20, 16, 1, 3);
        Fill(table, 0x50, 8, 4, 8);
        Fill(table, 0x90, 4, 12, 12);
        Fill(table, 0xC0, 2, 24, 24);
        Fill(table, 0xF0, 1, 48, 16);
        return table;

        static void Fill(byte[] target, int offset, int repeat, int startCode, int count)
        {
            for (int c = 0; c < count; c++)
                for (int r = 0; r < repeat; r++)
                    target[offset++] = (byte)(startCode + c);
        }
    }

    private static byte[] BuildDLen()
    {
        byte[] table = new byte[256];
        Array.Fill(table, (byte)3, 0x00, 32);
        Array.Fill(table, (byte)4, 0x20, 48);
        Array.Fill(table, (byte)5, 0x50, 64);
        Array.Fill(table, (byte)6, 0x90, 48);
        Array.Fill(table, (byte)7, 0xC0, 48);
        Array.Fill(table, (byte)8, 0xF0, 16);
        return table;
    }
}
