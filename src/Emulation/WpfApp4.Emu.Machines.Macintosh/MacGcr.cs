namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>
/// Sony 3.5" GCR 6-and-2 sector fields (Mac 400K/800K). Source: MAME flopimg.cpp (<c>gcr6_encode</c>, mac track builder) and
/// ap_dsk35.cpp; secondary source, not measured on a drive. Not a hot path: used when a track is built or a sector is stored.
/// </summary>
public static class MacGcr
{
    public const int TagBytes = 12;
    public const int SectorBytes = 512;
    private const int Groups = 175; // (12 + 512) bytes in groups of 3, the last group holds 2 bytes.

    private static readonly byte[] Nibbles =
    [
        0x96, 0x97, 0x9A, 0x9B, 0x9D, 0x9E, 0x9F, 0xA6, 0xA7, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB2, 0xB3,
        0xB4, 0xB5, 0xB6, 0xB7, 0xB9, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xCB, 0xCD, 0xCE, 0xCF, 0xD3,
        0xD6, 0xD7, 0xD9, 0xDA, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE5, 0xE6, 0xE7, 0xE9, 0xEA, 0xEB, 0xEC,
        0xED, 0xEE, 0xEF, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE, 0xFF,
    ];
    private static readonly sbyte[] Reverse = BuildReverse();

    private static sbyte[] BuildReverse()
    {
        sbyte[] table = new sbyte[256];
        Array.Fill(table, (sbyte)-1);
        for (int i = 0; i < Nibbles.Length; i++) table[Nibbles[i]] = (sbyte)i;
        return table;
    }

    /// <summary>Tracks 0-15 have 12 sectors, 16-31 have 11, 32-47 have 10, 48-63 have 9, 64-79 have 8.</summary>
    public static int SectorsInTrack(int track)
    {
        if (track is < 0 or > 79) throw new ArgumentOutOfRangeException(nameof(track));
        return 12 - track / 16;
    }

    public static byte EncodeNibble(int value) => Nibbles[value & 0x3F];
    public static int DecodeNibble(byte diskByte) => Reverse[diskByte];

    /// <summary>D5 AA 96, track, sector, side/track bit 6, format, XOR checksum, DE AA (10 disk bytes).</summary>
    public static byte[] EncodeAddressField(int track, int side, int sector, byte format)
    {
        int sideByte = ((track & 0x40) != 0 ? 1 : 0) | (side != 0 ? 0x20 : 0);
        int check = track ^ sector ^ sideByte ^ format;
        return [0xD5, 0xAA, 0x96, EncodeNibble(track), EncodeNibble(sector), EncodeNibble(sideByte), EncodeNibble(format), EncodeNibble(check), 0xDE, 0xAA];
    }

    public static bool TryDecodeAddressField(ReadOnlySpan<byte> field, out int track, out int side, out int sector, out byte format)
    {
        track = side = sector = 0; format = 0;
        if (field.Length < 10 || field[0] != 0xD5 || field[1] != 0xAA || field[2] != 0x96 || field[8] != 0xDE || field[9] != 0xAA) return false;
        int t = DecodeNibble(field[3]), s = DecodeNibble(field[4]), sd = DecodeNibble(field[5]), f = DecodeNibble(field[6]), c = DecodeNibble(field[7]);
        if ((t | s | sd | f | c) < 0 || ((t ^ s ^ sd ^ f) & 0x3F) != c) return false;
        track = t | ((sd & 1) << 6); side = (sd >> 5) & 1; sector = s; format = (byte)f;
        return true;
    }

    /// <summary>D5 AA AD, sector, 699 bytes of tag+data, 4 checksum bytes, DE AA (709 disk bytes).</summary>
    public static byte[] EncodeDataField(int sector, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data)
    {
        if (tag.Length != TagBytes) throw new ArgumentException("Tag must be 12 bytes.", nameof(tag));
        if (data.Length != SectorBytes) throw new ArgumentException("Sector data must be 512 bytes.", nameof(data));
        byte[] plain = new byte[Groups * 3];
        tag.CopyTo(plain); data.CopyTo(plain.AsSpan(TagBytes));
        byte[] field = new byte[3 + 1 + 699 + 4 + 2];
        field[0] = 0xD5; field[1] = 0xAA; field[2] = 0xAD; field[3] = EncodeNibble(sector);
        int pos = 4;
        byte ca = 0, cb = 0, cc = 0;
        for (int i = 0; i < Groups; i++)
        {
            bool last = i == Groups - 1;
            byte va = plain[3 * i], vb = plain[3 * i + 1], vc = plain[3 * i + 2];
            cc = (byte)((cc << 1) | (cc >> 7));
            int suma = ca + va + (cc & 1);
            ca = (byte)suma; va ^= cc;
            int sumb = cb + vb + (suma >> 8);
            cb = (byte)sumb; vb ^= ca;
            if (!last) cc = (byte)(cc + vc + (sumb >> 8));
            vc ^= cb;
            pos = WriteGroup(field, pos, va, vb, vc, last ? 3 : 4);
        }
        WriteGroup(field, pos, ca, cb, cc, 4);
        field[^2] = 0xDE; field[^1] = 0xAA;
        return field;
    }

    public static bool TryDecodeDataField(ReadOnlySpan<byte> field, out int sector, Span<byte> tag, Span<byte> data)
    {
        sector = 0;
        if (tag.Length != TagBytes) throw new ArgumentException("Tag must be 12 bytes.", nameof(tag));
        if (data.Length != SectorBytes) throw new ArgumentException("Sector data must be 512 bytes.", nameof(data));
        if (field.Length < 709 || field[0] != 0xD5 || field[1] != 0xAA || field[2] != 0xAD || field[^2] != 0xDE || field[^1] != 0xAA) return false;
        if ((sector = DecodeNibble(field[3])) < 0) return false;
        Span<byte> plain = stackalloc byte[Groups * 3];
        int pos = 4;
        byte ca = 0, cb = 0, cc = 0;
        for (int i = 0; i < Groups; i++)
        {
            bool last = i == Groups - 1;
            if (!ReadGroup(field, pos, last ? 3 : 4, out byte va, out byte vb, out byte vc)) return false;
            pos += last ? 3 : 4;
            cc = (byte)((cc << 1) | (cc >> 7));
            va ^= cc;
            int suma = ca + va + (cc & 1);
            ca = (byte)suma; vb ^= ca;
            int sumb = cb + vb + (suma >> 8);
            cb = (byte)sumb; vc ^= cb;
            if (!last) cc = (byte)(cc + vc + (sumb >> 8)); else vc = 0;
            plain[3 * i] = va; plain[3 * i + 1] = vb; plain[3 * i + 2] = vc;
        }
        if (!ReadGroup(field, pos, 4, out byte xa, out byte xb, out byte xc) || xa != ca || xb != cb || xc != cc) return false;
        plain[..TagBytes].CopyTo(tag); plain.Slice(TagBytes, SectorBytes).CopyTo(data);
        return true;
    }

    private static int WriteGroup(byte[] dest, int pos, byte va, byte vb, byte vc, int count)
    {
        dest[pos] = EncodeNibble(((va >> 2) & 0x30) | ((vb >> 4) & 0x0C) | ((vc >> 6) & 0x03));
        dest[pos + 1] = EncodeNibble(va); dest[pos + 2] = EncodeNibble(vb);
        if (count == 4) dest[pos + 3] = EncodeNibble(vc);
        return pos + count;
    }

    private static bool ReadGroup(ReadOnlySpan<byte> src, int pos, int count, out byte va, out byte vb, out byte vc)
    {
        va = vb = vc = 0;
        int e0 = DecodeNibble(src[pos]), e1 = DecodeNibble(src[pos + 1]), e2 = DecodeNibble(src[pos + 2]), e3 = count == 4 ? DecodeNibble(src[pos + 3]) : 0;
        if ((e0 | e1 | e2 | e3) < 0) return false;
        va = (byte)(((e0 << 2) & 0xC0) | e1); vb = (byte)(((e0 << 4) & 0xC0) | e2); vc = (byte)(((e0 << 6) & 0xC0) | e3);
        return true;
    }
}
