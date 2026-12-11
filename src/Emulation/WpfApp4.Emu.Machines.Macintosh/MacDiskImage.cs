using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>
/// 400K/800K Macintosh floppy image: raw <c>.dsk</c>/<c>.img</c> (409600, 819200 bytes) or Disk Copy 4.2 <c>.dc42</c>.
/// Sectors are stored track by track, side by side (MAME ap_dsk35.cpp, secondary source). The DC42 checksum adds each
/// big-endian word and rotates the sum right by one; the tag sum skips the first 12 tag bytes.
/// </summary>
public sealed class MacDiskImage
{
    public const int RawSize400K = 409600;
    public const int RawSize800K = 819200;
    private const int Dc42HeaderBytes = 0x54;
    private readonly byte[] _data;
    private readonly byte[]? _tags;
    private readonly byte[]? _header; // the 0x54 bytes of a Disk Copy 4.2 file, null for a raw image
    private bool[]? _unformatted; // per track and side: nothing has been written there yet, so the head finds no signal (null = every track is formatted)

    private MacDiskImage(byte[] data, byte[]? tags, int sides, byte format, string name, byte[]? header = null)
    { _data = data; _tags = tags; Sides = sides; Format = format; Name = name; _header = header; }

    /// <summary>True once a sector changed since the image was loaded or <see cref="ClearDirty"/> was called.</summary>
    public bool Dirty { get; private set; }
    public void ClearDirty() => Dirty = false;

    public int Sides { get; }
    public byte Format { get; }
    public string Name { get; }
    public bool HasTags => _tags is not null;

    /// <summary>
    /// A raw image of only zero bytes is blank media: every track reads as unformatted (no signal) until the System writes it, which is
    /// what makes it offer to initialize the disk. A track counts as formatted once a written address and data field was decoded.
    /// </summary>
    public bool IsFormatted(int track, int side) => _unformatted is null || !_unformatted[track * Sides + side];

    internal void MarkFormatted(int track, int side)
    {
        if (_unformatted is not null) _unformatted[track * Sides + side] = false;
    }

    public static MacDiskImage Load(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length == RawSize400K) return Blank(new(file, null, 1, 0x02, ""));
        if (file.Length == RawSize800K) return Blank(new(file, null, 2, 0x22, ""));
        if (file.Length < Dc42HeaderBytes || file[0] > 63 || file[0x52] != 1 || file[0x53] != 0)
            throw new InvalidDataException("Not a Macintosh 400K/800K image: expected a raw file of 409600 or 819200 bytes, or a Disk Copy 4.2 file.");
        uint dataSize = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x40)), tagSize = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x44));
        if (file.Length != Dc42HeaderBytes + (long)dataSize + tagSize) throw new InvalidDataException("Disk Copy 4.2 file length does not match its header.");
        byte encoding = file[0x50], format = file[0x51];
        int sides = encoding == 0x00 && dataSize == RawSize400K && format == 0x02 ? 1
            : encoding == 0x01 && dataSize == RawSize800K && format is 0x22 or 0x24 ? 2 : 0;
        if (sides == 0) throw new InvalidDataException($"Unsupported Disk Copy 4.2 encoding/format {encoding:X2}/{format:X2} or size {dataSize}; only 400K GCR (00/02) and 800K GCR (01/22 or 01/24) are supported.");
        if (tagSize != 0 && tagSize != dataSize / 512 * 12) throw new InvalidDataException("Disk Copy 4.2 tag area has the wrong length.");
        byte[] data = file.AsSpan(Dc42HeaderBytes, (int)dataSize).ToArray();
        byte[]? tags = tagSize == 0 ? null : file.AsSpan(Dc42HeaderBytes + (int)dataSize, (int)tagSize).ToArray();
        if (Checksum(data) != BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x48))) throw new InvalidDataException("Disk Copy 4.2 data checksum does not match.");
        if (tags is not null && Checksum(tags.AsSpan(12)) != BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x4C))) throw new InvalidDataException("Disk Copy 4.2 tag checksum does not match.");
        return new(data, tags, sides, format, Encoding.Latin1.GetString(file, 1, file[0]), file.AsSpan(0, Dc42HeaderBytes).ToArray());
    }

    private static MacDiskImage Blank(MacDiskImage image)
    {
        if (Array.TrueForAll(image._data, b => b == 0)) image._unformatted = new bool[80 * image.Sides];
        else return image;
        Array.Fill(image._unformatted, true);
        return image;
    }

    /// <summary>The image as a file: the raw sectors, or a Disk Copy 4.2 file with its checksums recomputed.</summary>
    public byte[] ToFileBytes()
    {
        if (_header is null) return (byte[])_data.Clone();
        byte[] file = new byte[Dc42HeaderBytes + _data.Length + (_tags?.Length ?? 0)];
        _header.CopyTo(file, 0);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x48), Checksum(_data));
        if (_tags is not null) BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x4C), Checksum(_tags.AsSpan(12)));
        _data.CopyTo(file, Dc42HeaderBytes);
        _tags?.CopyTo(file, Dc42HeaderBytes + _data.Length);
        return file;
    }

    /// <summary>Replaces a sector; the tag is kept only by Disk Copy images that carry tags. Marks the image dirty only if something differs.</summary>
    public void SetSector(int track, int side, int sector, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data)
    {
        if (data.Length != MacGcr.SectorBytes || tag.Length != MacGcr.TagBytes) throw new ArgumentException("Sector must be 512 data bytes and 12 tag bytes.");
        int index = SectorIndex(track, side, sector);
        Span<byte> target = _data.AsSpan(index * 512, 512);
        if (!target.SequenceEqual(data)) { data.CopyTo(target); Dirty = true; }
        if (_tags is null) return;
        Span<byte> tagTarget = _tags.AsSpan(index * MacGcr.TagBytes, MacGcr.TagBytes);
        if (!tagTarget.SequenceEqual(tag)) { tag.CopyTo(tagTarget); Dirty = true; }
    }

    public ReadOnlySpan<byte> GetSectorData(int track, int side, int sector) => _data.AsSpan(SectorIndex(track, side, sector) * 512, 512);

    public ReadOnlySpan<byte> GetSectorTag(int track, int side, int sector)
        => _tags is null ? new byte[MacGcr.TagBytes] : _tags.AsSpan(SectorIndex(track, side, sector) * MacGcr.TagBytes, MacGcr.TagBytes);

    private int SectorIndex(int track, int side, int sector)
    {
        int perTrack = MacGcr.SectorsInTrack(track);
        if (side < 0 || side >= Sides) throw new ArgumentOutOfRangeException(nameof(side));
        if (sector < 0 || sector >= perTrack) throw new ArgumentOutOfRangeException(nameof(sector));
        int before = 0;
        for (int t = 0; t < track; t++) before += MacGcr.SectorsInTrack(t) * Sides;
        return before + side * perTrack + sector;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (int i = 0; i + 1 < data.Length; i += 2) sum = BitOperations.RotateRight(sum + BinaryPrimitives.ReadUInt16BigEndian(data[i..]), 1);
        return sum;
    }
}
