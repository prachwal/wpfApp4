using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The Apple Lisa 400K floppy image without a ROM: both media formats, the Disk Copy 4.2 header and checksums (a sum of
/// big-endian words rotated right by one, the tag sum skipping the first 12 bytes), the 12-byte sector tags, the geometry
/// and the write-protect rule. The optional local BLU image covers a real vendor dump as it ships.
/// </summary>
public sealed class LisaDiskImageTests
{
    private const int HeaderBytes = 0x54;

    private static byte[] Pattern(int length, int seed) { byte[] b = new byte[length]; for (int i = 0; i < b.Length; i++) b[i] = (byte)(i * 7 + seed + (i >> 8)); return b; }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint chk = 0;
        for (int i = 0; i + 1 < data.Length; i += 2) chk = BitOperations.RotateRight(chk + BinaryPrimitives.ReadUInt16BigEndian(data[i..]), 1);
        return chk;
    }

    private static byte[] BuildDc42(byte[] data, byte[] tags, byte encoding = 0x00, byte format = 0x02, bool fixSums = true, int trailing = 0, string name = "Test")
    {
        byte[] file = new byte[HeaderBytes + data.Length + tags.Length + trailing];
        byte[] nameBytes = Encoding.Latin1.GetBytes(name);
        file[0] = (byte)nameBytes.Length;
        nameBytes.CopyTo(file, 1);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x40), (uint)data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x44), (uint)tags.Length);
        if (fixSums)
        {
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x48), Checksum(data));
            if (tags.Length >= LisaDiskImage.TagBytes) BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x4C), Checksum(tags.AsSpan(LisaDiskImage.TagBytes)));
        }

        file[0x50] = encoding; file[0x51] = format; file[0x52] = 1;
        data.CopyTo(file, HeaderBytes);
        tags.CopyTo(file, HeaderBytes + data.Length);
        return file;
    }

    [Fact]
    public void Geometry_is_80_tracks_of_two_sides_and_five_sectors()
    {
        Assert.Equal(800, LisaDiskImage.SectorCount);
        Assert.Equal(409600, LisaDiskImage.RawSize);
        Assert.Equal(9600, LisaDiskImage.TagAreaSize);
        Assert.Equal(419284, HeaderBytes + LisaDiskImage.RawSize + LisaDiskImage.TagAreaSize);
    }

    [Fact]
    public void Raw_image_round_trips_in_track_then_side_order_without_tags()
    {
        byte[] raw = Pattern(LisaDiskImage.RawSize, 5);
        LisaDiskImage image = LisaDiskImage.Load(raw);
        Assert.False(image.HasTags);
        Assert.False(image.Dirty);
        Assert.Equal("", image.Name);
        Assert.Equal(raw.AsSpan(0, 512).ToArray(), image.GetSectorData(0, 0, 0).ToArray());
        // Track 3, side 1, sector 2: two sides of five sectors per track, then the side and the sector.
        Assert.Equal(37, (3 * 2 + 1) * 5 + 2);
        Assert.Equal(raw.AsSpan(37 * 512, 512).ToArray(), image.GetSectorData(3, 1, 2).ToArray());
        Assert.Equal(image.GetSectorData(79, 1, 4).ToArray(), image.GetSectorData(799).ToArray());
        Assert.Equal(new byte[12], image.GetSectorTag(3, 1, 2).ToArray());
        Assert.Equal(raw, image.ToFileBytes());
    }

    [Fact]
    public void Dc42_with_tags_round_trips_with_its_header_and_tags()
    {
        byte[] data = Pattern(LisaDiskImage.RawSize, 9), tags = Pattern(LisaDiskImage.TagAreaSize, 2);
        LisaDiskImage image = LisaDiskImage.Load(BuildDc42(data, tags));
        Assert.True(image.HasTags);
        Assert.Equal("Test", image.Name);
        Assert.Equal(data.AsSpan(0, 512).ToArray(), image.GetSectorData(0, 0, 0).ToArray());
        Assert.Equal(tags.AsSpan(0, 12).ToArray(), image.GetSectorTag(0, 0, 0).ToArray());
        Assert.Equal(tags.AsSpan(12 * 555, 12).ToArray(), image.GetSectorTag(555).ToArray());

        byte[] file = image.ToFileBytes();
        Assert.Equal(HeaderBytes + LisaDiskImage.RawSize + LisaDiskImage.TagAreaSize, file.Length);
        LisaDiskImage again = LisaDiskImage.Load(file); // Load refuses a file whose checksums are wrong
        Assert.Equal("Test", again.Name);
        Assert.Equal(image.GetSectorData(40, 1, 3).ToArray(), again.GetSectorData(40, 1, 3).ToArray());
        Assert.Equal(image.GetSectorTag(40, 1, 3).ToArray(), again.GetSectorTag(40, 1, 3).ToArray());
    }

    [Fact]
    public void Dc42_without_a_tag_area_holds_data_only()
    {
        byte[] data = Pattern(LisaDiskImage.RawSize, 4);
        LisaDiskImage image = LisaDiskImage.Load(BuildDc42(data, []));
        Assert.False(image.HasTags);
        Assert.False(image.Dirty);
        Assert.Equal(data.AsSpan(700 * 512, 512).ToArray(), image.GetSectorData(700).ToArray());
        Assert.Equal(new byte[12], image.GetSectorTag(700).ToArray());

        byte[] file = image.ToFileBytes();
        Assert.Equal(HeaderBytes + LisaDiskImage.RawSize, file.Length);
        Assert.False(LisaDiskImage.Load(file).HasTags);
    }

    [Fact]
    public void Writing_one_sector_keeps_the_tag_of_sector_zero()
    {
        byte[] tags = Pattern(LisaDiskImage.TagAreaSize, 7);
        LisaDiskImage image = LisaDiskImage.Load(BuildDc42(Pattern(LisaDiskImage.RawSize, 1), tags));
        byte[] sectorZeroTag = image.GetSectorTag(0, 0, 0).ToArray(), sectorZeroData = image.GetSectorData(0, 0, 0).ToArray();

        Assert.True(image.SetSector(12, 1, 4, Pattern(12, 33), Pattern(512, 77)));
        Assert.True(image.Dirty);
        Assert.Equal(sectorZeroTag, image.GetSectorTag(0, 0, 0).ToArray());
        Assert.Equal(sectorZeroData, image.GetSectorData(0, 0, 0).ToArray());
        Assert.Equal(Pattern(12, 33), image.GetSectorTag(12, 1, 4).ToArray());
        Assert.Equal(Pattern(512, 77), image.GetSectorData(12, 1, 4).ToArray());
    }

    [Fact]
    public void Raw_image_of_another_size_is_refused_with_a_message()
    {
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(new byte[1000]));
        Assert.Contains("409600", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dc42_with_another_data_size_encoding_or_tag_area_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(BuildDc42(Pattern(819200, 1), [])));      // data size
        Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(BuildDc42(Pattern(LisaDiskImage.RawSize, 1), [], 0x01, 0x22))); // 800K
        Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(BuildDc42(Pattern(LisaDiskImage.RawSize, 1), [], 0x00, 0x22))); // format
        Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(BuildDc42(Pattern(LisaDiskImage.RawSize, 1), new byte[12]))); // tag area
    }

    [Fact]
    public void Dc42_with_a_wrong_checksum_is_refused()
    {
        byte[] dataFile = BuildDc42(Pattern(LisaDiskImage.RawSize, 1), Pattern(LisaDiskImage.TagAreaSize, 1));
        dataFile[HeaderBytes + 100] ^= 0xFF;
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(dataFile));
        Assert.Contains("checksum", ex.Message, StringComparison.OrdinalIgnoreCase);

        byte[] tagFile = BuildDc42(Pattern(LisaDiskImage.RawSize, 1), Pattern(LisaDiskImage.TagAreaSize, 1));
        tagFile[HeaderBytes + LisaDiskImage.RawSize + 12] ^= 0x55;
        Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(tagFile));
    }

    [Fact]
    public void Dc42_checksum_skips_the_first_twelve_tag_bytes()
    {
        byte[] file = BuildDc42(Pattern(LisaDiskImage.RawSize, 1), Pattern(LisaDiskImage.TagAreaSize, 1));
        file[HeaderBytes + LisaDiskImage.RawSize + 3] ^= 0x55;
        LisaDiskImage image = LisaDiskImage.Load(file);
        Assert.Equal(Pattern(12, 1)[3] ^ 0x55, image.GetSectorTag(0, 0, 0)[3]);
    }

    [Fact]
    public void Dc42_with_zero_checksums_and_trailing_bytes_is_accepted()
    {
        byte[] data = Pattern(LisaDiskImage.RawSize, 6), tags = Pattern(LisaDiskImage.TagAreaSize, 6);
        byte[] file = BuildDc42(data, tags, fixSums: false, trailing: 44);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x48)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x4C)));
        LisaDiskImage image = LisaDiskImage.Load(file);
        Assert.Equal("Test", image.Name);
        Assert.Equal(tags.AsSpan(0, 12).ToArray(), image.GetSectorTag(0, 0, 0).ToArray());
        Assert.Equal(HeaderBytes + LisaDiskImage.RawSize + LisaDiskImage.TagAreaSize, image.ToFileBytes().Length);
    }

    [Fact]
    public void Dc42_shorter_than_its_header_declares_is_refused()
    {
        byte[] file = BuildDc42(Pattern(LisaDiskImage.RawSize, 1), Pattern(LisaDiskImage.TagAreaSize, 1));
        Assert.Throws<InvalidDataException>(() => LisaDiskImage.Load(file[..^1]));
    }

    [Fact]
    public void Sector_coordinates_outside_the_geometry_are_refused()
    {
        LisaDiskImage image = LisaDiskImage.Load(Pattern(LisaDiskImage.RawSize, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(80, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(-1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(0, 2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(0, 0, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(0, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(800));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorTag(800));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.SetSector(80, 0, 0, new byte[12], new byte[512]));
        Assert.Throws<ArgumentException>(() => image.SetSector(0, 0, 0, new byte[11], new byte[512]));
        Assert.Throws<ArgumentException>(() => image.SetSector(0, 0, 0, new byte[12], new byte[511]));
    }

    [Fact]
    public void Write_on_a_protected_medium_changes_nothing()
    {
        byte[] raw = Pattern(LisaDiskImage.RawSize, 8);
        LisaDiskImage image = LisaDiskImage.Load(raw);
        image.WriteProtected = true;
        Assert.False(image.SetSector(0, 0, 1, new byte[12], Pattern(512, 99)));
        Assert.False(image.Dirty);
        Assert.Equal(raw.AsSpan(512, 512).ToArray(), image.GetSectorData(0, 0, 1).ToArray());

        image.WriteProtected = false;
        Assert.True(image.SetSector(0, 0, 1, new byte[12], Pattern(512, 99)));
        Assert.True(image.Dirty);
        Assert.Equal(Pattern(512, 99), image.GetSectorData(0, 0, 1).ToArray());
    }

    [Fact]
    public void Set_sector_marks_the_image_dirty_only_when_something_changes()
    {
        byte[] raw = Pattern(LisaDiskImage.RawSize, 3);
        LisaDiskImage image = LisaDiskImage.Load(raw);
        Assert.False(image.Dirty);
        Assert.Equal(12, (1 * 2 + 0) * 5 + 2); // track 1, side 0, sector 2
        Assert.True(image.SetSector(1, 0, 2, new byte[12], raw.AsSpan(12 * 512, 512).ToArray())); // the same bytes again
        Assert.False(image.Dirty);

        Assert.True(image.SetSector(1, 0, 2, new byte[12], Pattern(512, 44)));
        Assert.True(image.Dirty);
        image.ClearDirty();
        Assert.False(image.Dirty);
        Assert.Equal(Pattern(512, 44), image.ToFileBytes().AsSpan(12 * 512, 512).ToArray());
    }

    [Fact]
    public void Blank_is_a_formatted_empty_400K_medium_with_valid_checksums()
    {
        LisaDiskImage image = LisaDiskImage.Blank("New Disk");
        Assert.True(image.HasTags);
        Assert.Equal("New Disk", image.Name);
        Assert.False(image.Dirty);
        Assert.Equal(new byte[512], image.GetSectorData(0, 0, 0).ToArray());
        Assert.Equal(new byte[512], image.GetSectorData(79, 1, 4).ToArray());
        Assert.Equal(new byte[12], image.GetSectorTag(79, 1, 4).ToArray());

        byte[] file = image.ToFileBytes();
        Assert.Equal(HeaderBytes + LisaDiskImage.RawSize + LisaDiskImage.TagAreaSize, file.Length);
        Assert.Equal(0x00, file[0x50]);
        Assert.Equal(0x02, file[0x51]);
        LisaDiskImage again = LisaDiskImage.Load(file); // zero sums are "not set", an all-zero medium hashes to zero
        Assert.Equal("New Disk", again.Name);
        Assert.True(again.HasTags);
    }

    [Fact]
    public void Dc42_written_back_after_a_write_keeps_its_name_and_valid_checksums()
    {
        byte[] tags = Pattern(LisaDiskImage.TagAreaSize, 5);
        LisaDiskImage image = LisaDiskImage.Load(BuildDc42(Pattern(LisaDiskImage.RawSize, 2), tags, name: "LisaTest"));
        byte[] sector = Pattern(512, 77), tag = Pattern(12, 33);
        Assert.True(image.SetSector(5, 1, 4, tag, sector));
        Assert.Equal(sector, image.ToFileBytes().AsSpan(((5 * 2 + 1) * 5 + 4) * 512 + HeaderBytes, 512).ToArray());

        LisaDiskImage again = LisaDiskImage.Load(image.ToFileBytes()); // Load refuses a file whose checksums are wrong
        Assert.Equal("LisaTest", again.Name);
        Assert.True(again.HasTags);
        Assert.Equal(sector, again.GetSectorData(5, 1, 4).ToArray());
        Assert.Equal(tag, again.GetSectorTag(5, 1, 4).ToArray());
        Assert.Equal(tags.AsSpan(0, 12).ToArray(), again.GetSectorTag(0, 0, 0).ToArray());
    }

    [LocalLisaDiskImageFact]
    public void LocalBluImageParsesAndOpensWithTheLisaBootBlock()
    {
        string path = LocalLisaDiskImageFactAttribute.FindLocalImage()!;
        LisaDiskImage image = LisaDiskImage.Load(File.ReadAllBytes(path));
        Assert.True(image.HasTags);
        Assert.Equal("-not a Macintosh disk-", image.Name); // the header's own Pascal length, not the 64-byte field
        Assert.False(image.WriteProtected);
        Assert.Equal(800, LisaDiskImage.SectorCount);
        Assert.Equal(512, image.GetSectorData(799).Length); // the last sector of 800 is readable
        Assert.Throws<ArgumentOutOfRangeException>(() => image.GetSectorData(800));

        ReadOnlySpan<byte> sectorZero = image.GetSectorData(0, 0, 0);
        Assert.Equal(Convert.FromHexString("3E7C09BC47FA01B6"), sectorZero[..8].ToArray());
        Assert.Equal(Convert.FromHexString("AAAAAAAAAAAAAAAA00000000"), image.GetSectorTag(0, 0, 0).ToArray());
        int jump = sectorZero.IndexOf(Convert.FromHexString("4EB900FE0088"));
        Assert.True(jump >= 0, "the boot block has to call the ROM routine at $00FE0088 (JSR $00FE0088)");
    }

    [LocalLisaDiskImageFact]
    public void LocalBluImageWritesBackAsDiskCopyWithValidChecksums()
    {
        string path = LocalLisaDiskImageFactAttribute.FindLocalImage()!;
        byte[] original = File.ReadAllBytes(path);
        LisaDiskImage image = LisaDiskImage.Load(original);
        byte[] file = image.ToFileBytes();
        Assert.Equal(HeaderBytes + LisaDiskImage.RawSize + LisaDiskImage.TagAreaSize, file.Length); // the 44-byte pad is dropped
        Assert.Equal(image.Name, LisaDiskImage.Load(file).Name);
        Assert.Equal(original.AsSpan(HeaderBytes, LisaDiskImage.RawSize).ToArray(), file.AsSpan(HeaderBytes, LisaDiskImage.RawSize).ToArray());
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x48)));
    }
}

public sealed class LocalLisaDiskImageFactAttribute : FactAttribute
{
    public LocalLisaDiskImageFactAttribute()
    {
        if (FindLocalImage() is null) Skip = "Optional local Apple Lisa 400K disk image is not present.";
    }

    internal static string? FindLocalImage()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "applelisa", "blu400", "BLU090_400k.dc42");
            if (File.Exists(candidate) && new FileInfo(candidate).Length >= 0x54 + LisaDiskImage.RawSize) return candidate;
        }

        return null;
    }
}
