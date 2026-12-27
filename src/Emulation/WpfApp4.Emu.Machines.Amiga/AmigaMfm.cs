namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Amiga MFM track as trackdisk reads it: a 700 byte gap of $AA, then 11 sectors of 1088 bytes. A sector is the preamble
/// $AAAA $AAAA, the sync $4489 $4489, the info long (odd, even), a 16 byte label (odd longs, then even), the header
/// checksum, the data checksum and 512 data bytes (odd bits, then even). Data bits sit on the even bit positions of a
/// long, clock bits on the odd ones; a clock bit is set where both neighbouring data bits are 0. Checksums are the XOR of
/// the masked longs.
/// </summary>
public static class AmigaMfm
{
    public const int TrackBytes = 12668;
    public const int TrackWords = TrackBytes / 2;
    public const int SectorsPerTrack = 11;
    public const int SectorBytes = 512;
    public const ushort SyncWord = 0x4489;
    private const int SectorMfmBytes = 1088;
    private const int GapLongs = (TrackBytes - SectorsPerTrack * SectorMfmBytes) / 4; // 175
    private const int DataLongs = 14, SectorLongs = 270; // long index of the first data long within a sector after the sync
    private const uint DataMask = 0x55555555u, ClockMask = 0xAAAAAAAAu, Literal = 0xAAAAAAAAu, SyncLong = 0x44894489u;

    /// <summary>Writes the MFM bytes of one track (cylinder * 2 + head in the ADF) into <paramref name="track"/>.</summary>
    public static void EncodeTrack(ReadOnlySpan<byte> image, int cylinder, int head, Span<byte> track)
    {
        int trackIndex = cylinder * 2 + head;
        EncodeTrackSectors(image.Slice(trackIndex * SectorsPerTrack * SectorBytes, SectorsPerTrack * SectorBytes), trackIndex, track);
    }

    /// <summary>Writes the MFM bytes of one 5632-byte AmigaDOS track into <paramref name="track"/>.</summary>
    public static void EncodeTrackSectors(ReadOnlySpan<byte> trackSectors, int trackIndex, Span<byte> track)
    {
        int offset = 0;
        for (int i = 0; i < GapLongs; i++) PutLiteral(track, ref offset, Literal);
        for (int sector = 0; sector < SectorsPerTrack; sector++)
            EncodeSector(trackSectors.Slice(sector * SectorBytes, SectorBytes), trackIndex, sector, track, ref offset);
    }

    /// <summary>Decodes every sector of <paramref name="trackIndex"/> whose header and data checksums are valid into the ADF image; returns how many.</summary>
    public static int DecodeTrack(ReadOnlySpan<byte> track, Span<byte> image, int trackIndex) =>
        DecodeTrack(track, image, trackIndex, 0, out _);

    /// <summary>
    /// Scans the track circularly from <paramref name="startWord"/> (where a write began) and decodes the first valid copy
    /// of each sector into the image. Returns how many sectors were valid; <paramref name="changed"/> is true only when an
    /// image byte differs.
    /// </summary>
    public static int DecodeTrack(ReadOnlySpan<byte> track, Span<byte> image, int trackIndex, int startWord, out bool changed)
    {
        int valid = 0, seen = 0;
        changed = false;
        for (int step = 0; step < TrackWords; step++)
        {
            int word = (startWord + step) % TrackWords;
            if (TrackWord(track, word) != SyncWord || TrackWord(track, word + 1) != SyncWord) continue;
            if (TryDecodeSector(track, word + 2, trackIndex, image, ref seen, ref changed)) valid++;
        }
        return valid;
    }

    private static void EncodeSector(ReadOnlySpan<byte> data, int trackIndex, int sector, Span<byte> track, ref int offset)
    {
        PutLiteral(track, ref offset, Literal);
        PutLiteral(track, ref offset, SyncLong);
        uint info = 0xFF000000u | (uint)(trackIndex << 16) | (uint)(sector << 8) | (uint)(SectorsPerTrack - sector);
        uint infoOdd = (info >> 1) & DataMask, infoEven = info & DataMask;
        PutData(track, ref offset, infoOdd);
        PutData(track, ref offset, infoEven);
        for (int i = 0; i < 8; i++) PutData(track, ref offset, 0); // the label is 16 zero bytes: 4 odd longs, 4 even longs
        PutChecksum(track, ref offset, (infoOdd ^ infoEven) & DataMask);
        uint dataSum = 0;
        for (int j = 0; j < SectorBytes / 4; j++)
        {
            uint raw = ReadBigEndian(data, j * 4);
            dataSum ^= ((raw >> 1) & DataMask) ^ (raw & DataMask);
        }
        PutChecksum(track, ref offset, dataSum & DataMask);
        for (int j = 0; j < SectorBytes / 4; j++) PutData(track, ref offset, (ReadBigEndian(data, j * 4) >> 1) & DataMask);
        for (int j = 0; j < SectorBytes / 4; j++) PutData(track, ref offset, ReadBigEndian(data, j * 4) & DataMask);
    }

    private static bool TryDecodeSector(ReadOnlySpan<byte> track, int start, int trackIndex, Span<byte> image, ref int seen, ref bool changed)
    {
        uint info = Raw(Long(track, start, 0), Long(track, start, 1));
        if (((info >> 16) & 0xFF) != (uint)trackIndex) return false;
        int sector = (int)((info >> 8) & 0xFF);
        if (sector >= SectorsPerTrack) return false;
        uint headerSum = 0;
        for (int i = 0; i < 10; i++) headerSum ^= Long(track, start, i); // info and label
        if (Raw(Long(track, start, 10), Long(track, start, 11)) != (headerSum & DataMask)) return false;
        uint dataSum = 0;
        for (int i = DataLongs; i < SectorLongs; i++) dataSum ^= Long(track, start, i);
        if (Raw(Long(track, start, 12), Long(track, start, 13)) != (dataSum & DataMask)) return false;
        if ((seen & (1 << sector)) != 0) return false; // a later copy of a sector does not win
        seen |= 1 << sector;
        int destination = (trackIndex * SectorsPerTrack + sector) * SectorBytes;
        for (int j = 0; j < SectorBytes / 4; j++)
        {
            uint raw = Raw(Long(track, start, DataLongs + j), Long(track, start, DataLongs + SectorBytes / 4 + j));
            for (int b = 0; b < 4; b++)
            {
                byte value = (byte)(raw >> (24 - 8 * b));
                int at = destination + j * 4 + b;
                if (image[at] == value) continue;
                image[at] = value;
                changed = true;
            }
        }
        return true;
    }

    // The clock bit above a data bit reads the previous long's bit 0 (the bit before it on the disk).
    // perf-reviewed 2026-12-08: branch-free per long; runs once per track change or write-back, not per cycle.
    private static void PutData(Span<byte> track, ref int offset, uint data)
    {
        uint zeros = ~data & DataMask;
        uint across = (track[offset - 1] & 1) == 0 ? 0x80000000u : 0u;
        uint clock = ((zeros << 1) & ((zeros >> 1) | across)) & ClockMask;
        PutLiteral(track, ref offset, data | clock);
    }

    // Checksums are stored as an odd long and an even long, like data.
    private static void PutChecksum(Span<byte> track, ref int offset, uint sum)
    {
        PutData(track, ref offset, (sum >> 1) & DataMask);
        PutData(track, ref offset, sum & DataMask);
    }

    private static void PutLiteral(Span<byte> track, ref int offset, uint value)
    {
        track[offset] = (byte)(value >> 24); track[offset + 1] = (byte)(value >> 16);
        track[offset + 2] = (byte)(value >> 8); track[offset + 3] = (byte)value;
        offset += 4;
    }

    private static uint Long(ReadOnlySpan<byte> track, int start, int index) =>
        ((uint)TrackWord(track, start + index * 2) << 16) | TrackWord(track, start + index * 2 + 1);

    private static ushort TrackWord(ReadOnlySpan<byte> track, int word)
    {
        int i = (word % TrackWords) * 2;
        return (ushort)((track[i] << 8) | track[i + 1]);
    }

    private static uint Raw(uint odd, uint even) => ((odd & DataMask) << 1) | (even & DataMask);

    private static uint ReadBigEndian(ReadOnlySpan<byte> data, int at) =>
        ((uint)data[at] << 24) | ((uint)data[at + 1] << 16) | ((uint)data[at + 2] << 8) | data[at + 3];
}
