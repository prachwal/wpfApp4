using System.IO;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2.Services;

internal static class Apple2Disk2Codec13
{
    public const int SectorCount = 13;
    public const int ImageSize = Apple2Disk2Card.TrackCount * SectorCount * Apple2Disk2Card.SectorSize;
    public const int TrackByteCount = 6_656;
    private static readonly byte[] FiveToEight =
    [
        0xAB, 0xAD, 0xAE, 0xAF, 0xB5, 0xB6, 0xB7, 0xBA,
        0xBB, 0xBD, 0xBE, 0xBF, 0xD6, 0xD7, 0xDA, 0xDB,
        0xD0, 0xDE, 0xDF, 0xEA, 0xEB, 0xED, 0xEE, 0xEF,
        0xF5, 0xF6, 0xF7, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE
    ];
    private static readonly sbyte[] EightToFive = CreateReverseTable();
    private static readonly byte[] PhysicalSectorOrder = [0, 10, 7, 4, 1, 11, 8, 5, 2, 12, 9, 6, 3];

    public static byte[][] Encode(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != ImageSize) throw new InvalidDataException("A 13-sector .d13 image must be exactly 116,480 bytes.");
        byte[][] tracks = new byte[Apple2Disk2Card.TrackCount][];
        for (int track = 0; track < tracks.Length; track++) tracks[track] = EncodeTrack(image, track);
        return tracks;
    }

    public static byte[] Decode(byte[][] tracks, byte[] original)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(original);
        if (tracks.Length != Apple2Disk2Card.TrackCount || original.Length != ImageSize)
            throw new ArgumentException("Disk II 13-sector track set or image size is invalid.");
        byte[] image = original.ToArray();
        for (int track = 0; track < tracks.Length; track++)
        {
            if (tracks[track] is not { Length: > 0 } stream) continue;
            _ = DecodeTrack(stream, track, image);
        }
        return image;
    }

    private static byte[] EncodeTrack(byte[] image, int track)
    {
        byte[] result = new byte[TrackByteCount];
        int bitPosition = 0;
        for (int sync = 0; sync < 16; sync++) WriteSync(result, ref bitPosition);
        Span<byte> encoded = stackalloc byte[411];
        for (int physical = 0; physical < SectorCount; physical++)
        {
            int sector = PhysicalSectorOrder[physical];
            WriteByte(result, ref bitPosition, 0xD5);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xB5);
            WriteFourAndFour(result, ref bitPosition, 254);
            WriteFourAndFour(result, ref bitPosition, track);
            WriteFourAndFour(result, ref bitPosition, sector);
            WriteFourAndFour(result, ref bitPosition, 254 ^ track ^ sector);
            WriteByte(result, ref bitPosition, 0xDE);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xEB);

            for (int sync = 0; sync < 12; sync++) WriteSync(result, ref bitPosition);
            WriteByte(result, ref bitPosition, 0xD5);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xAD);
            int offset = (track * SectorCount + sector) * Apple2Disk2Card.SectorSize;
            EncodeFiveAndThree(encoded, image.AsSpan(offset, Apple2Disk2Card.SectorSize));
            foreach (byte value in encoded) WriteByte(result, ref bitPosition, value);
            WriteByte(result, ref bitPosition, 0xDE);
            WriteByte(result, ref bitPosition, 0xAA);
            WriteByte(result, ref bitPosition, 0xEB);
            for (int sync = 0; sync < 16; sync++) WriteSync(result, ref bitPosition);
        }
        while (bitPosition <= result.Length * 8 - 10) WriteSync(result, ref bitPosition);
        return result;
    }

    internal static int DecodeTrack(ReadOnlySpan<byte> stream, int track, byte[] image)
    {
        int totalBits = stream.Length * 8;
        int decodedSectors = 0;
        Span<byte> encoded = stackalloc byte[411];
        Span<byte> sectorData = stackalloc byte[Apple2Disk2Card.SectorSize];
        for (int bit = 0; bit < totalBits - 112; bit++)
        {
            if (ReadByte(stream, bit) != 0xD5 || ReadByte(stream, bit + 8) != 0xAA || ReadByte(stream, bit + 16) != 0xB5) continue;
            int header = bit + 24;
            int volume = ReadFourAndFour(stream, header); header += 16;
            int headerTrack = ReadFourAndFour(stream, header); header += 16;
            int sector = ReadFourAndFour(stream, header); header += 16;
            int checksum = ReadFourAndFour(stream, header);
            if ((uint)sector >= SectorCount || headerTrack != track || checksum != (volume ^ headerTrack ^ sector)) continue;

            int data = FindDataPrologue(stream, header + 48, totalBits, bit);
            if (data < 0) continue;
            for (int index = 0; index < encoded.Length; index++) encoded[index] = ReadByte(stream, data + 24 + index * 8);
            if (!TryDecodeFiveAndThree(encoded, sectorData)) continue;
            int destination = (track * SectorCount + sector) * Apple2Disk2Card.SectorSize;
            sectorData.CopyTo(image.AsSpan(destination, sectorData.Length));
            decodedSectors++;
            bit = data + 24 + encoded.Length * 8;
        }
        return decodedSectors;
    }

    internal static void EncodeFiveAndThree(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        Span<byte> values = stackalloc byte[411];
        int secondary = 0;
        for (int index = 0; index < 255; index += 5)
        {
            byte d = source[index + 3];
            byte e = source[index + 4];
            values[secondary++] = (byte)(((source[index] & 7) << 2) | (((d >> 2) & 1) << 1) | ((e >> 2) & 1));
            values[secondary++] = (byte)(((source[index + 1] & 7) << 2) | (d & 2) | ((e >> 1) & 1));
            values[secondary++] = (byte)(((source[index + 2] & 7) << 2) | ((d & 1) << 1) | (e & 1));
        }
        values[secondary++] = (byte)(source[255] & 7);

        int primary = 154;
        for (int index = 0; index < source.Length; index++) values[primary++] = (byte)(source[index] >> 3);
        values[410] = values[409];
        for (int index = 409; index > 0; index--) values[index] ^= values[index - 1];
        for (int index = 0; index < values.Length; index++) destination[index] = FiveToEight[values[index]];
    }

    internal static bool TryDecodeFiveAndThree(ReadOnlySpan<byte> encoded, Span<byte> destination)
    {
        Span<byte> values = stackalloc byte[411];
        for (int index = 0; index < values.Length; index++)
        {
            sbyte value = EightToFive[encoded[index]];
            if (value < 0) return false;
            values[index] = (byte)value;
        }
        for (int index = 1; index < values.Length - 1; index++) values[index] ^= values[index - 1];
        if (values[410] != values[409]) return false;

        int secondary = 0;
        for (int index = 0; index < 255; index += 5)
        {
            byte a = values[secondary++];
            byte b = values[secondary++];
            byte c = values[secondary++];
            int primary = 154 + index / 5 * 5;
            int dLow = (((a & 2) >> 1) << 2) | (((b & 2) >> 1) << 1) | ((c & 2) >> 1);
            int eLow = ((a & 1) << 2) | ((b & 1) << 1) | (c & 1);
            destination[index] = (byte)((values[primary] << 3) | ((a >> 2) & 7));
            destination[index + 1] = (byte)((values[primary + 1] << 3) | ((b >> 2) & 7));
            destination[index + 2] = (byte)((values[primary + 2] << 3) | ((c >> 2) & 7));
            destination[index + 3] = (byte)((values[primary + 3] << 3) | dLow);
            destination[index + 4] = (byte)((values[primary + 4] << 3) | eLow);
        }
        destination[255] = (byte)((values[409] << 3) | values[153]);
        return true;
    }

    private static int FindDataPrologue(ReadOnlySpan<byte> stream, int start, int totalBits, int headerStart)
    {
        int end = Math.Min(totalBits - 24, headerStart + 5_000);
        for (int bit = start; bit < end; bit++)
            if (ReadByte(stream, bit) == 0xD5 && ReadByte(stream, bit + 8) == 0xAA && ReadByte(stream, bit + 16) == 0xAD)
                return bit;
        return -1;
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
        bitPosition++;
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

    private static sbyte[] CreateReverseTable()
    {
        sbyte[] reverse = new sbyte[256];
        Array.Fill(reverse, (sbyte)-1);
        for (int index = 0; index < FiveToEight.Length; index++) reverse[FiveToEight[index]] = (sbyte)index;
        return reverse;
    }
}
