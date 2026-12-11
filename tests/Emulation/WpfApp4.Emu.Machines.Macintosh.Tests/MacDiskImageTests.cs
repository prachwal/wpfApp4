using System.Buffers.Binary;
using System.Numerics;

namespace WpfApp4.Emu.Machines.Macintosh.Tests;

/// <summary>Floppy image and GCR sector codec (no ROM needed). Layout: MAME ap_dsk35.cpp / flopimg.cpp (secondary source).</summary>
public sealed class MacDiskImageTests
{
    private static byte[] Pattern(int length, int seed) { byte[] b = new byte[length]; for (int i = 0; i < b.Length; i++) b[i] = (byte)(i * 7 + seed + (i >> 8)); return b; }

    private static uint Checksum(ReadOnlySpan<byte> data, uint chk = 0)
    {
        for (int i = 0; i < data.Length; i += 2) chk = BitOperations.RotateRight(chk + BinaryPrimitives.ReadUInt16BigEndian(data[i..]), 1);
        return chk;
    }

    private static byte[] BuildDc42(byte[] data, byte[] tags, byte encoding, byte format, bool fixSums = true)
    {
        byte[] file = new byte[0x54 + data.Length + tags.Length];
        file[0] = 4; "Test"u8.CopyTo(file.AsSpan(1));
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x40), (uint)data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x44), (uint)tags.Length);
        if (fixSums)
        {
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x48), Checksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x4C), Checksum(tags.AsSpan(12)));
        }
        file[0x50] = encoding; file[0x51] = format; file[0x52] = 1;
        data.CopyTo(file, 0x54); tags.CopyTo(file, 0x54 + data.Length);
        return file;
    }

    [Theory]
    [InlineData(0, 12)] [InlineData(15, 12)] [InlineData(16, 11)] [InlineData(31, 11)] [InlineData(32, 10)]
    [InlineData(47, 10)] [InlineData(48, 9)] [InlineData(63, 9)] [InlineData(64, 8)] [InlineData(79, 8)]
    public void Speed_zones_have_12_to_8_sectors(int track, int sectors) => Assert.Equal(sectors, MacGcr.SectorsInTrack(track));

    [Fact]
    public void Sector_counts_give_400K_and_800K()
    {
        int total = 0;
        for (int track = 0; track < 80; track++) total += MacGcr.SectorsInTrack(track);
        Assert.Equal(800, total);
        Assert.Equal(409600, total * 512);
    }

    [Fact]
    public void Gcr_table_is_the_64_disk_bytes_and_inverts()
    {
        Assert.Equal(0x96, MacGcr.EncodeNibble(0)); Assert.Equal(0xFF, MacGcr.EncodeNibble(63)); Assert.Equal(0xD3, MacGcr.EncodeNibble(31));
        for (int v = 0; v < 64; v++) Assert.Equal(v, MacGcr.DecodeNibble(MacGcr.EncodeNibble(v)));
        Assert.Equal(-1, MacGcr.DecodeNibble(0x00)); Assert.Equal(-1, MacGcr.DecodeNibble(0x95));
    }

    [Fact]
    public void Address_field_round_trips_and_has_marks_and_xor_checksum()
    {
        byte[] field = MacGcr.EncodeAddressField(track: 70, side: 1, sector: 5, format: 0x22);
        Assert.Equal(new byte[] { 0xD5, 0xAA, 0x96 }, field[..3]);
        Assert.Equal(new byte[] { 0xDE, 0xAA }, field[^2..]);
        Assert.Equal(MacGcr.EncodeNibble(70 & 0x3F), field[3]);
        Assert.Equal(MacGcr.EncodeNibble(0x01 | 0x20), field[5]); // track bit 6 + side
        int check = 70 ^ 5 ^ (0x01 | 0x20) ^ 0x22;
        Assert.Equal(MacGcr.EncodeNibble(check & 0x3F), field[7]);
        Assert.True(MacGcr.TryDecodeAddressField(field, out int track, out int side, out int sector, out byte format));
        Assert.Equal((70, 1, 5, (byte)0x22), (track, side, sector, format));
    }

    [Fact]
    public void Address_field_with_bad_checksum_is_refused()
    {
        byte[] field = MacGcr.EncodeAddressField(3, 0, 2, 0x22);
        field[7] = MacGcr.EncodeNibble(MacGcr.DecodeNibble(field[7]) ^ 1);
        Assert.False(MacGcr.TryDecodeAddressField(field, out _, out _, out _, out _));
    }

    [Fact]
    public void Data_field_round_trips_tag_and_512_bytes_in_709_disk_bytes()
    {
        byte[] data = Pattern(512, 3), tag = Pattern(12, 99);
        byte[] field = MacGcr.EncodeDataField(7, tag, data);
        Assert.Equal(3 + 1 + 699 + 4 + 2, field.Length);
        Assert.Equal(new byte[] { 0xD5, 0xAA, 0xAD }, field[..3]);
        Assert.Equal(MacGcr.EncodeNibble(7), field[3]);
        Assert.Equal(new byte[] { 0xDE, 0xAA }, field[^2..]);
        Assert.All(field[3..^2], b => Assert.NotEqual(-1, MacGcr.DecodeNibble(b)));
        byte[] tagOut = new byte[12], dataOut = new byte[512];
        Assert.True(MacGcr.TryDecodeDataField(field, out int sector, tagOut, dataOut));
        Assert.Equal(7, sector); Assert.Equal(tag, tagOut); Assert.Equal(data, dataOut);
    }

    [Fact]
    public void Data_field_with_a_flipped_bit_fails_the_checksum()
    {
        byte[] field = MacGcr.EncodeDataField(0, new byte[12], Pattern(512, 1));
        field[300] = MacGcr.EncodeNibble(MacGcr.DecodeNibble(field[300]) ^ 4);
        Assert.False(MacGcr.TryDecodeDataField(field, out _, new byte[12], new byte[512]));
    }

    [Fact]
    public void All_zero_and_all_ff_sectors_round_trip()
    {
        foreach (byte fill in new byte[] { 0x00, 0xFF })
        {
            byte[] data = new byte[512], tag = new byte[12]; Array.Fill(data, fill); Array.Fill(tag, fill);
            byte[] tagOut = new byte[12], dataOut = new byte[512];
            Assert.True(MacGcr.TryDecodeDataField(MacGcr.EncodeDataField(11, tag, data), out _, tagOut, dataOut));
            Assert.Equal(data, dataOut); Assert.Equal(tag, tagOut);
        }
    }

    [Fact]
    public void Raw_800K_image_loads_and_reads_sectors_in_track_order()
    {
        byte[] raw = Pattern(819200, 5);
        MacDiskImage image = MacDiskImage.Load(raw);
        Assert.Equal(2, image.Sides); Assert.Equal(0x22, image.Format); Assert.False(image.HasTags);
        // track 16 side 1 sector 2: 16 tracks of 12 sectors x2 sides, then side 0 of track 16 (11), then 2
        int index = (16 * 12 * 2) + 11 + 2;
        Assert.Equal(raw.AsSpan(index * 512, 512).ToArray(), image.GetSectorData(16, 1, 2).ToArray());
        Assert.Equal(new byte[12], image.GetSectorTag(16, 1, 2).ToArray());
    }

    [Fact]
    public void Raw_400K_image_is_single_sided_format_02()
    {
        MacDiskImage image = MacDiskImage.Load(Pattern(409600, 1));
        Assert.Equal(1, image.Sides); Assert.Equal(0x02, image.Format);
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(0, 1, 0));
    }

    [Fact]
    public void Raw_image_of_other_size_is_refused_with_a_message()
    {
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => MacDiskImage.Load(new byte[1000]));
        Assert.Contains("409600", ex.Message);
    }

    [Fact]
    public void Dc42_800K_loads_data_tags_and_checksums()
    {
        byte[] data = Pattern(819200, 9), tags = Pattern(1600 * 12, 2);
        MacDiskImage image = MacDiskImage.Load(BuildDc42(data, tags, 0x01, 0x22));
        Assert.True(image.HasTags); Assert.Equal(2, image.Sides); Assert.Equal(0x22, image.Format); Assert.Equal("Test", image.Name);
        Assert.Equal(data.AsSpan(512, 512).ToArray(), image.GetSectorData(0, 0, 1).ToArray()); // side 0, sector 1: the first side of track 0 holds sectors 0-11
    }

    [Fact]
    public void Dc42_with_wrong_data_checksum_is_refused_with_a_message()
    {
        byte[] file = BuildDc42(Pattern(409600, 1), Pattern(800 * 12, 1), 0x00, 0x02);
        file[0x54 + 100] ^= 0xFF;
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => MacDiskImage.Load(file));
        Assert.Contains("checksum", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dc42_with_wrong_tag_checksum_is_refused_but_first_12_tag_bytes_are_not_summed()
    {
        byte[] data = Pattern(409600, 1), tags = Pattern(800 * 12, 1);
        byte[] changedFirstTag = BuildDc42(data, tags, 0x00, 0x02); changedFirstTag[0x54 + data.Length + 3] ^= 0x55;
        Assert.NotNull(MacDiskImage.Load(changedFirstTag)); // excluded from the tag sum
        byte[] changedLaterTag = BuildDc42(data, tags, 0x00, 0x02); changedLaterTag[0x54 + data.Length + 12] ^= 0x55;
        Assert.Throws<InvalidDataException>(() => MacDiskImage.Load(changedLaterTag));
    }

    [Fact]
    public void Dc42_with_unsupported_encoding_or_truncated_file_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => MacDiskImage.Load(BuildDc42(Pattern(1474560, 1), Pattern(2880 * 12, 1), 0x03, 0x02)));
        byte[] good = BuildDc42(Pattern(409600, 1), Pattern(800 * 12, 1), 0x00, 0x02);
        Assert.Throws<InvalidDataException>(() => MacDiskImage.Load(good[..^1]));
    }

    [Fact]
    public void Image_sector_survives_gcr_encode_decode()
    {
        MacDiskImage image = MacDiskImage.Load(Pattern(819200, 4));
        byte[] field = MacGcr.EncodeDataField(3, image.GetSectorTag(40, 1, 3), image.GetSectorData(40, 1, 3));
        byte[] tag = new byte[12], data = new byte[512];
        Assert.True(MacGcr.TryDecodeDataField(field, out _, tag, data));
        Assert.Equal(image.GetSectorData(40, 1, 3).ToArray(), data);
    }

    [Fact]
    public void Set_sector_marks_the_image_dirty_only_when_something_changes_and_raw_bytes_follow()
    {
        byte[] raw = Pattern(409600, 4);
        MacDiskImage image = MacDiskImage.Load(raw);
        Assert.False(image.Dirty);
        image.SetSector(0, 0, 3, new byte[12], raw.AsSpan(3 * 512, 512)); // same bytes again
        Assert.False(image.Dirty);
        byte[] changed = Pattern(512, 99);
        image.SetSector(0, 0, 3, new byte[12], changed);
        Assert.True(image.Dirty);
        byte[] file = image.ToFileBytes();
        Assert.Equal(raw.Length, file.Length);
        Assert.Equal(changed, file.AsSpan(3 * 512, 512).ToArray());
        Assert.Equal(raw.AsSpan(0, 3 * 512).ToArray(), file.AsSpan(0, 3 * 512).ToArray());
        image.ClearDirty();
        Assert.False(image.Dirty);
    }

    [Fact]
    public void Dc42_written_back_keeps_header_tags_and_valid_checksums()
    {
        byte[] data = Pattern(819200, 2), tags = Pattern(1600 * 12, 5);
        MacDiskImage image = MacDiskImage.Load(BuildDc42(data, tags, 0x01, 0x22));
        byte[] sector = Pattern(512, 77), tag = Pattern(12, 33);
        image.SetSector(5, 1, 4, tag, sector);
        MacDiskImage again = MacDiskImage.Load(image.ToFileBytes()); // Load refuses a file whose checksums are wrong
        Assert.Equal(sector, again.GetSectorData(5, 1, 4).ToArray());
        Assert.Equal(tag, again.GetSectorTag(5, 1, 4).ToArray());
        Assert.Equal(image.Name, again.Name);
        Assert.Equal(2, again.Sides);
    }
}
