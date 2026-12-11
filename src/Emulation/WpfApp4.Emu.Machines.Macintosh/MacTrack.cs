namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>
/// Bit stream of one 400K/800K track as the head sees it (2 us cells, MSB first). Layout per MAME flopimg.cpp (secondary source):
/// five speed zones with 12..8 sectors of 6208 bits each (sync, address field, sync, data field), 2:1 interleave, the rest of the
/// track filled with sync. Built when a track is first read, not per bit.
/// </summary>
public static class MacTrack
{
    private static readonly int[] Rpm = [394, 429, 472, 525, 590];
    private static readonly byte[] SyncPattern = [0xFF, 0x3F, 0xCF, 0xF3, 0xFC, 0xFF]; // five self-sync FF bytes in 48 bits
    public const int SectorBits = 6208;

    public static int BitCount(int track) => 30_318_342 / Rpm[Math.Min(track / 16, 4)];

    public static byte[] Build(MacDiskImage image, int track, int side)
    {
        int sectors = MacGcr.SectorsInTrack(track), total = BitCount(track);
        byte[] bits = new byte[(total + 7) / 8];
        if (!image.IsFormatted(track, side)) return bits; // blank media: no flux changes at all
        int pregap = total - sectors * SectorBits;
        for (int i = 0; i < pregap; i++) if ((SyncPattern[(i % 48) >> 3] & (0x80 >> (i & 7))) != 0) bits[i >> 3] |= (byte)(0x80 >> (i & 7));
        int[] slot = new int[sectors];
        for (int i = 0, si = 0; i < sectors; i++) { slot[si] = i; si = (si + 2) % sectors; if (si == 0) si++; }
        int pos = pregap;
        byte[] buffer = new byte[SectorBits / 8];
        foreach (int sector in slot)
        {
            int n = 0;
            for (int i = 0; i < 8; i++) { SyncPattern.CopyTo(buffer, n); n += 6; }
            byte[] address = MacGcr.EncodeAddressField(track, side, sector, image.Format);
            address.CopyTo(buffer, n); n += address.Length; buffer[n++] = 0xFF;
            SyncPattern.CopyTo(buffer, n); n += 6;
            byte[] data = MacGcr.EncodeDataField(sector, image.GetSectorTag(track, side, sector), image.GetSectorData(track, side, sector));
            data.CopyTo(buffer, n); n += data.Length; buffer[n++] = 0xFF; buffer[n++] = 0xFF;
            for (int i = 0; i < n * 8; i++, pos++) if ((buffer[i >> 3] & (0x80 >> (i & 7))) != 0) bits[pos >> 3] |= (byte)(0x80 >> (pos & 7));
        }
        return bits;
    }

    /// <summary>
    /// Reads a track bit stream back into the image: every address field of this track and side followed by a data field with a
    /// good checksum replaces that sector. Bytes are cut as the IWM does (shift until bit 7 is set). The stream is scanned
    /// three times round so a field that crosses the index mark is found once, in the middle copy. Returns the sectors taken.
    /// Fields damaged by a torn write fail their checksum and leave the old sector in place.
    /// </summary>
    public static int Decode(ReadOnlySpan<byte> bits, int count, MacDiskImage image, int track, int side)
    {
        int n = 0, capacity = 3 * count / 8 + 16;
        byte[] bytes = new byte[capacity];
        int[] ends = new int[capacity];
        int rsh = 0;
        for (int i = 0; i < 3 * count; i++)
        {
            int p = i < count ? i : i < 2 * count ? i - count : i - 2 * count;
            rsh = (rsh << 1) | ((bits[p >> 3] >> (7 - (p & 7))) & 1);
            if ((rsh & 0x80) != 0 && n < capacity) { bytes[n] = (byte)rsh; ends[n++] = i; rsh = 0; }
            else if ((rsh & 0x80) != 0) rsh = 0;
        }
        int taken = 0;
        Span<byte> tag = stackalloc byte[MacGcr.TagBytes], data = stackalloc byte[MacGcr.SectorBytes];
        for (int k = 0; k + 10 <= n; k++)
        {
            if (ends[k] < count) continue;
            if (ends[k] >= 2 * count) break;
            if (bytes[k] != 0xD5 || bytes[k + 1] != 0xAA || bytes[k + 2] != 0x96) continue;
            if (!MacGcr.TryDecodeAddressField(bytes.AsSpan(k, 10), out int t, out int s, out int sector, out _) || t != track || s != side || sector >= MacGcr.SectorsInTrack(track)) continue;
            for (int d = k + 10; d < k + 70 && d + 709 <= n; d++)
            {
                if (bytes[d] != 0xD5 || bytes[d + 1] != 0xAA || bytes[d + 2] != 0xAD) continue;
                if (MacGcr.TryDecodeDataField(bytes.AsSpan(d, 709), out int found, tag, data) && found == sector) { image.SetSector(track, side, sector, tag, data); taken++; }
                break;
            }
        }
        if (taken > 0) image.MarkFormatted(track, side);
        return taken;
    }
}
