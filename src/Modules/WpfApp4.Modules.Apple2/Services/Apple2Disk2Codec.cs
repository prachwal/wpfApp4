using System.IO;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2.Services;

internal static class Apple2Disk2Codec
{
    public const int TrackByteCount = 6_656;
    private static readonly byte[] SixToEight =
    [
        0x96, 0x97, 0x9A, 0x9B, 0x9D, 0x9E, 0x9F, 0xA6,
        0xA7, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB2, 0xB3,
        0xB4, 0xB5, 0xB6, 0xB7, 0xB9, 0xBA, 0xBB, 0xBC,
        0xBD, 0xBE, 0xBF, 0xCB, 0xCD, 0xCE, 0xCF, 0xD3,
        0xD6, 0xD7, 0xD9, 0xDA, 0xDB, 0xDC, 0xDD, 0xDE,
        0xDF, 0xE5, 0xE6, 0xE7, 0xE9, 0xEA, 0xEB, 0xEC,
        0xED, 0xEE, 0xEF, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6,
        0xF7, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE, 0xFF
    ];
    private static readonly sbyte[] EightToSix = CreateReverseTable();

    public static byte[][] Encode(byte[] image, bool prodosOrder)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != Apple2Disk2Card.ImageSize) throw new InvalidDataException("A 16-sector Disk II image must be 140 KiB.");
        byte[][] tracks = new byte[Apple2Disk2Card.TrackCount][];
        for (int track = 0; track < tracks.Length; track++) tracks[track] = EncodeTrack(image, track, prodosOrder);
        return tracks;
    }

    public static byte[] Decode(byte[][] tracks, bool prodosOrder, byte[] original)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(original);
        if (tracks.Length != Apple2Disk2Card.TrackCount || original.Length != Apple2Disk2Card.ImageSize)
            throw new ArgumentException("Disk II track set or image size is invalid.");
        byte[] image = original.ToArray();
        int multiplier = prodosOrder ? 8 : 7;
        for (int track = 0; track < tracks.Length; track++)
        {
            if (tracks[track] is not { Length: > 0 } stream) continue;
            _ = DecodeTrack(stream, track, multiplier, image);
        }
        return image;
    }

    private static byte[] EncodeTrack(byte[] image, int track, bool prodosOrder)
    {
        byte[] result = new byte[TrackByteCount];
        int bitPosition = 0;
        for (int sync = 0; sync < 16; sync++) WriteSync(result, ref bitPosition);
        int multiplier = prodosOrder ? 8 : 7;
        Span<byte> encoded = stackalloc byte[343];
        for (int sector = 0; sector < Apple2Disk2Card.SectorCount; sector++)
        {
            WriteByte(result, ref bitPosition, 0xD5);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0x96);
            WriteFourAndFour(result, ref bitPosition, 254);
            WriteFourAndFour(result, ref bitPosition, track);
            WriteFourAndFour(result, ref bitPosition, sector);
            WriteFourAndFour(result, ref bitPosition, 254 ^ track ^ sector);
            WriteByte(result, ref bitPosition, 0xDE);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xEB);

            for (int sync = 0; sync < 7; sync++) WriteSync(result, ref bitPosition);
            WriteByte(result, ref bitPosition, 0xD5);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xAD);
            int logicalSector = sector == 15 ? 15 : sector * multiplier % 15;
            int offset = (track * Apple2Disk2Card.SectorCount + logicalSector) * Apple2Disk2Card.SectorSize;
            EncodeSixAndTwo(encoded, image.AsSpan(offset, Apple2Disk2Card.SectorSize));
            foreach (byte value in encoded) WriteByte(result, ref bitPosition, value);
            WriteByte(result, ref bitPosition, 0xDE);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xEB);
            for (int sync = 0; sync < 16; sync++) WriteSync(result, ref bitPosition);
        }
        while (bitPosition <= result.Length * 8 - 10) WriteSync(result, ref bitPosition);
        return result;
    }

    internal static int DecodeTrack(ReadOnlySpan<byte> stream, int track, int multiplier, byte[] image)
    {
        int totalBits = stream.Length * 8;
        int decodedSectors = 0;
        Span<byte> encoded = stackalloc byte[343];
        Span<byte> sectorData = stackalloc byte[Apple2Disk2Card.SectorSize];
        for (int bit = 0; bit < totalBits - 112; bit++)
        {
            if (ReadByte(stream, bit) != 0xD5 || ReadByte(stream, bit + 8) != 0xAA || ReadByte(stream, bit + 16) != 0x96) continue;
            int header = bit + 24;
            int volume = ReadFourAndFour(stream, header); header += 16;
            int headerTrack = ReadFourAndFour(stream, header); header += 16;
            int sector = ReadFourAndFour(stream, header); header += 16;
            int checksum = ReadFourAndFour(stream, header);
            if ((uint)sector >= Apple2Disk2Card.SectorCount || headerTrack != track
                || checksum != (volume ^ headerTrack ^ sector)) continue;

            int data = FindDataPrologue(stream, header + 48, totalBits, bit);
            if (data < 0) continue;
            for (int index = 0; index < encoded.Length; index++) encoded[index] = ReadByte(stream, data + 24 + index * 8);
            if (!TryDecodeSixAndTwo(encoded, sectorData)) continue;
            int logicalSector = sector == 15 ? 15 : sector * multiplier % 15;
            int destination = (track * Apple2Disk2Card.SectorCount + logicalSector) * Apple2Disk2Card.SectorSize;
            sectorData.CopyTo(image.AsSpan(destination, sectorData.Length));
            decodedSectors++;
            bit = data + 24 + encoded.Length * 8;
        }
        return decodedSectors;
    }

    private static int FindDataPrologue(ReadOnlySpan<byte> stream, int start, int totalBits, int headerStart)
    {
        int end = Math.Min(totalBits - 24, headerStart + 5_000);
        for (int bit = start; bit < end; bit++)
        {
            if (ReadByte(stream, bit) == 0xD5 && ReadByte(stream, bit + 8) == 0xAA && ReadByte(stream, bit + 16) == 0xAD)
                return bit;
        }
        return -1;
    }

    internal static void EncodeSixAndTwo(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        Span<byte> values = stackalloc byte[343];
        for (int index = 0; index < 84; index++)
            values[index] = (byte)(ReversePair(source[index] & 3) | (ReversePair(source[index + 86] & 3) << 2) | (ReversePair(source[index + 172] & 3) << 4));
        values[84] = (byte)(ReversePair(source[84] & 3) | (ReversePair(source[170] & 3) << 2));
        values[85] = (byte)(ReversePair(source[85] & 3) | (ReversePair(source[171] & 3) << 2));
        for (int index = 0; index < 256; index++) values[86 + index] = (byte)(source[index] >> 2);
        values[342] = values[341];
        for (int index = 341; index > 0; index--) values[index] ^= values[index - 1];
        for (int index = 0; index < values.Length; index++) destination[index] = SixToEight[values[index]];
    }

    internal static bool TryDecodeSixAndTwo(ReadOnlySpan<byte> encoded, Span<byte> destination)
    {
        Span<byte> values = stackalloc byte[343];
        for (int index = 0; index < values.Length; index++)
        {
            sbyte value = EightToSix[encoded[index]];
            if (value < 0) return false;
            values[index] = (byte)value;
        }
        for (int index = 1; index < values.Length - 1; index++) values[index] ^= values[index - 1];
        if (values[342] != values[341]) return false;

        for (int index = 0; index < 84; index++)
        {
            destination[index] = (byte)((values[86 + index] << 2) | ReversePair(values[index] & 3));
            destination[index + 86] = (byte)((values[86 + index + 86] << 2) | ReversePair((values[index] >> 2) & 3));
            destination[index + 172] = (byte)((values[86 + index + 172] << 2) | ReversePair((values[index] >> 4) & 3));
        }
        destination[84] = (byte)((values[170] << 2) | ReversePair(values[84] & 3));
        destination[170] = (byte)((values[256] << 2) | ReversePair((values[84] >> 2) & 3));
        destination[85] = (byte)((values[171] << 2) | ReversePair(values[85] & 3));
        destination[171] = (byte)((values[257] << 2) | ReversePair((values[85] >> 2) & 3));
        return true;
    }

    private static void WriteFourAndFour(Span<byte> destination, ref int bitPosition, int value)
    {
        WriteByte(destination, ref bitPosition, (byte)((value >> 1) | 0xAA));
        WriteByte(destination, ref bitPosition, (byte)(value | 0xAA));
    }

    private static int ReadFourAndFour(ReadOnlySpan<byte> source, int bitPosition)
    {
        int first = ReadByte(source, bitPosition);
        int second = ReadByte(source, bitPosition + 8);
        return ((first << 1) | 1) & second;
    }

    private static void WriteSync(Span<byte> destination, ref int bitPosition)
    {
        WriteByte(destination, ref bitPosition, 0xFF);
        bitPosition += 2;
    }

    private static void WriteByte(Span<byte> destination, ref int bitPosition, byte value)
    {
        for (int bit = 7; bit >= 0; bit--)
        {
            if ((value & (1 << bit)) != 0) destination[bitPosition >> 3] |= (byte)(0x80 >> (bitPosition & 7));
            bitPosition++;
        }
    }

    private static byte ReadByte(ReadOnlySpan<byte> source, int bitPosition)
    {
        byte value = 0;
        for (int bit = 0; bit < 8; bit++)
            value = (byte)((value << 1) | ((source[(bitPosition + bit) >> 3] >> (7 - ((bitPosition + bit) & 7))) & 1));
        return value;
    }

    private static byte ReversePair(int value) => (byte)(((value & 1) << 1) | ((value & 2) >> 1));

    private static sbyte[] CreateReverseTable()
    {
        sbyte[] reverse = new sbyte[256];
        Array.Fill(reverse, (sbyte)-1);
        for (int index = 0; index < SixToEight.Length; index++) reverse[SixToEight[index]] = (sbyte)index;
        return reverse;
    }
}
