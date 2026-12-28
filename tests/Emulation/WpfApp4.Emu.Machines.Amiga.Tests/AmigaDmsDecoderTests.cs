using System.Buffers.Binary;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaDmsDecoderTests
{
    [Fact]
    public void DecodeToAdfHeavy1DecodesSingleSymbolAndLastOffsetReuse()
    {
        // Build a minimal valid DMS archive with one HEAVY1 (mode 5) track:
        // - Character table: 2 symbols -> 0x41 ('A', len 1), 256 (match len 3, len 1)
        // - Position table: single symbol 13 (np - 1 = repeat last offset) -> wait: use 2 symbols:
        //   2 (dist=2..3, len 1) and 13 (repeat last offset, len 1).
        // Payload emits: 'A', 'B', 'C'? Simpler: single char table not enough for 'B'; use 3 chars:
        // 0x41 ('A', len 2), 0x42 ('B', len 2), 256 (match len 3, len 1).
        // Actually use canonical codes with 0x41 (len 2, 10), 0x42 (len 2, 11), 256 (len 1, 0):
        // Wait: match first? Emit 'A' (10), 'B' (11), match(len=3, j=2, extra=1 -> dist=3? No dist=1):
        // j=1 (dist=1, len 1, code 0), j=13 (lastOffset, len 1, code 1).
        // Emit 'A' (10), 'A' (10), match (0) + j=1 (0) -> copies 3 'A's (dist=1), match (0) + j=13 (1) -> copies 3 'A's (dist=1).
        // Total output: 8 bytes of 'A'! Wait: dist=1 from 'A','A' copies 'A','A','A' cleanly.
        var bits = new BitWriter();

        // read_tree_c: n = 257 (symbols 0..256), only 0x41 and 256 have length 1.
        bits.Write(257, 9);
        for (int i = 0; i < 257; i++)
        {
            bits.Write(i is 0x41 or 256 ? 1 : 0, 5);
        }

        // read_tree_p: n = 14 (np for HEAVY1), only j=1 (dist=1) and j=13 (lastOffset) have length 1.
        bits.Write(14, 5);
        for (int i = 0; i < 14; i++)
        {
            bits.Write(i is 1 or 13 ? 1 : 0, 4);
        }

        // Data: 'A' (0), 'A' (0), match(1)+j=1(0) -> 3 'A's, match(1)+j=13(1) -> 3 'A's. Total = 8 bytes.
        bits.Write(0, 1); // 'A'
        bits.Write(0, 1); // 'A'
        bits.Write(1, 1); // match len=3
        bits.Write(0, 1); // j=1 -> dist=1, lastOffset=1
        bits.Write(1, 1); // match len=3
        bits.Write(1, 1); // j=13 -> repeat lastOffset=1
        byte[] packed = bits.ToArray();

        byte[] expected = new byte[8];
        Array.Fill(expected, (byte)'A');

        byte[] dms = BuildSingleTrackDms(track: 0, cmode: 5, flags: 0x02, packed, rleLen: (ushort)expected.Length, unpkLen: (ushort)expected.Length, usum: AmigaDmsDecoder.Checksum16(expected));

        byte[] adf = AmigaDmsDecoder.DecodeToAdf(dms);

        Assert.Equal(AmigaFloppy.ImageBytes, adf.Length);
        Assert.Equal(expected, adf[..expected.Length]);
    }

    [Fact]
    public void DecodeToAdfHeavy2OxygeneCuzcoDecodesValidAdf()
    {
        string dmsPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "images", "amiga", "demos", "Oxygene-Cuzco.dms");
        if (!File.Exists(dmsPath))
            return;

        byte[] dms = File.ReadAllBytes(dmsPath);
        byte[] adf = AmigaDmsDecoder.DecodeToAdf(dms);

        Assert.Equal(AmigaFloppy.ImageBytes, adf.Length);
        Assert.Equal((byte)'D', adf[0]);
        Assert.Equal((byte)'O', adf[1]);
        Assert.Equal((byte)'S', adf[2]);
    }

    private static byte[] BuildSingleTrackDms(ushort track, byte cmode, byte flags, byte[] packed, ushort rleLen, ushort unpkLen, ushort usum)
    {
        byte[] result = new byte[AmigaDmsDecoder.FileHeaderBytes + AmigaDmsDecoder.TrackHeaderBytes + packed.Length];
        result[0] = (byte)'D';
        result[1] = (byte)'M';
        result[2] = (byte)'S';
        result[3] = (byte)'!';
        ushort headerCrc = AmigaDmsDecoder.Crc16(result.AsSpan(4, 50));
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(54, 2), headerCrc);

        Span<byte> th = result.AsSpan(AmigaDmsDecoder.FileHeaderBytes, AmigaDmsDecoder.TrackHeaderBytes);
        th[0] = (byte)'T';
        th[1] = (byte)'R';
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(2, 2), track);
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(6, 2), (ushort)packed.Length);
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(8, 2), rleLen);
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(10, 2), unpkLen);
        th[12] = flags;
        th[13] = cmode;
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(14, 2), usum);
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(16, 2), AmigaDmsDecoder.Crc16(packed));
        BinaryPrimitives.WriteUInt16BigEndian(th.Slice(18, 2), AmigaDmsDecoder.Crc16(th.Slice(0, 18)));

        packed.CopyTo(result.AsSpan(AmigaDmsDecoder.FileHeaderBytes + AmigaDmsDecoder.TrackHeaderBytes));
        return result;
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private uint _buffer;
        private int _bits;

        public void Write(int value, int bitCount)
        {
            _buffer = (_buffer << bitCount) | ((uint)value & ((1u << bitCount) - 1u));
            _bits += bitCount;
            while (_bits >= 8)
            {
                _bits -= 8;
                _bytes.Add((byte)(_buffer >> _bits));
                _buffer &= (1u << _bits) - 1u;
            }
        }

        public byte[] ToArray()
        {
            if (_bits > 0)
            {
                _bytes.Add((byte)(_buffer << (8 - _bits)));
                _buffer = 0;
                _bits = 0;
            }
            return [.. _bytes];
        }
    }
}
