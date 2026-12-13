using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// Apple Lisa 400K floppy image for the Sony 3.5" drive: <see cref="Tracks"/> x <see cref="Sides"/> x
/// <see cref="SectorsPerTrack"/> sectors of 512 data bytes plus a 12-byte tag. Stored track-major, then side, then sector,
/// which is the order both media formats use. A raw 409600-byte file carries the data only (the tags read as zero); a
/// Disk Copy 4.2 file carries a 0x54-byte header, the data and optionally the tag area. The checksum adds the big-endian
/// words and rotates the sum right by one, and the tag sum skips the first 12 tag bytes - the definition
/// <c>MacDiskImage</c> uses, so a file written here is accepted by Disk Copy.
/// </summary>
public sealed class LisaDiskImage
{
    public const int Tracks = 80;
    public const int Sides = 2;
    public const int SectorsPerTrack = 5;
    public const int SectorCount = Tracks * Sides * SectorsPerTrack;
    public const int SectorBytes = 512;
    public const int TagBytes = 12;
    /// <summary>A raw image: data only, no tags.</summary>
    public const int RawSize = SectorCount * SectorBytes;
    /// <summary>The Disk Copy 4.2 tag area of a full 400K image.</summary>
    public const int TagAreaSize = SectorCount * TagBytes;
    private const int Dc42HeaderBytes = 0x54;
    private const int MaxNameBytes = 63;
    // The tags of an image without a tag area are all zero; one shared buffer keeps a tag read allocation free.
    private static readonly byte[] ZeroTag = new byte[TagBytes];
    private readonly byte[] _data;
    private readonly byte[]? _tags;
    private readonly byte[]? _header; // the 0x54 bytes of a Disk Copy 4.2 file, null for a raw image

    private LisaDiskImage(byte[] data, byte[]? tags, string name, byte[]? header)
    { _data = data; _tags = tags; Name = name; _header = header; }

    /// <summary>True once a sector changed since the image was loaded or <see cref="ClearDirty"/> was called.</summary>
    public bool Dirty { get; private set; }
    public void ClearDirty() => Dirty = false;

    /// <summary>The disk name from the Disk Copy 4.2 header; empty for a raw image.</summary>
    public string Name { get; }

    /// <summary>True when the image holds a tag area, so <see cref="GetSectorTag"/> returns stored tags.</summary>
    public bool HasTags => _tags is not null;

    /// <summary>Set by the drive from the medium's write-protect tab; a protected image refuses every write.</summary>
    public bool WriteProtected { get; set; }

    /// <summary>
    /// Reads a raw 409600-byte image or a Disk Copy 4.2 image of encoding 0x00 and format 0x02. Trailing bytes past the
    /// data and tag areas are ignored (dumpers pad files), and a zero checksum means "not set" - Disk Copy writes those.
    /// A non-zero checksum has to match the content. The image keeps a copy of the caller's array.
    /// </summary>
    public static LisaDiskImage Load(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length == RawSize) return new((byte[])file.Clone(), null, "", null);
        if (file.Length < Dc42HeaderBytes || file[0] > MaxNameBytes || file[0x52] != 1 || file[0x53] != 0)
            throw new InvalidDataException("Not an Apple Lisa 400K image: expected a raw file of 409600 bytes or a Disk Copy 4.2 file.");
        uint dataSize = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x40)), tagSize = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x44));
        if (dataSize != RawSize) throw new InvalidDataException($"Unsupported Disk Copy 4.2 data size {dataSize}; an Apple Lisa 400K image holds {RawSize} bytes.");
        byte encoding = file[0x50], format = file[0x51];
        if (encoding != 0x00 || format != 0x02)
            throw new InvalidDataException($"Unsupported Disk Copy 4.2 encoding/format {encoding:X2}/{format:X2}; only Apple Lisa 400K (00/02) is supported.");
        if (tagSize != 0 && tagSize != TagAreaSize)
            throw new InvalidDataException($"Unsupported Disk Copy 4.2 tag area of {tagSize} bytes; expected 0 or {TagAreaSize}.");
        if (file.Length < Dc42HeaderBytes + (long)RawSize + tagSize)
            throw new InvalidDataException($"Disk Copy 4.2 file holds {file.Length} bytes, its header declares {Dc42HeaderBytes + (long)RawSize + tagSize}.");
        byte[] data = file.AsSpan(Dc42HeaderBytes, RawSize).ToArray();
        byte[]? tags = tagSize == 0 ? null : file.AsSpan(Dc42HeaderBytes + RawSize, TagAreaSize).ToArray();
        uint dataChecksum = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x48));
        if (dataChecksum != 0 && dataChecksum != Checksum(data)) throw new InvalidDataException("Disk Copy 4.2 data checksum does not match.");
        if (tags is not null)
        {
            uint tagChecksum = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x4C));
            if (tagChecksum != 0 && tagChecksum != Checksum(tags.AsSpan(TagBytes))) throw new InvalidDataException("Disk Copy 4.2 tag checksum does not match.");
        }

        return new(data, tags, Encoding.Latin1.GetString(file, 1, file[0]), file.AsSpan(0, Dc42HeaderBytes).ToArray());
    }

    /// <summary>A formatted but empty 400K medium: zeroed data and tags, with a Disk Copy 4.2 header that carries the name.</summary>
    public static LisaDiskImage Blank(string name = "")
    {
        ArgumentNullException.ThrowIfNull(name);
        byte[] nameBytes = Encoding.Latin1.GetBytes(name);
        if (nameBytes.Length > MaxNameBytes) throw new ArgumentException($"A Disk Copy 4.2 name holds at most {MaxNameBytes} bytes.", nameof(name));
        byte[] header = new byte[Dc42HeaderBytes];
        header[0] = (byte)nameBytes.Length;
        nameBytes.CopyTo(header, 1);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0x40), RawSize);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0x44), TagAreaSize);
        header[0x50] = 0x00; header[0x51] = 0x02; header[0x52] = 0x01; header[0x53] = 0x00;
        return new(new byte[RawSize], new byte[TagAreaSize], name, header);
    }

    /// <summary>The image as a file: the raw sectors, or a Disk Copy 4.2 file with its checksums recomputed and its header kept.</summary>
    public byte[] ToFileBytes()
    {
        if (_header is null) return (byte[])_data.Clone();
        byte[] file = new byte[Dc42HeaderBytes + _data.Length + (_tags?.Length ?? 0)];
        _header.CopyTo(file, 0);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x48), Checksum(_data));
        if (_tags is not null) BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x4C), Checksum(_tags.AsSpan(TagBytes)));
        _data.CopyTo(file, Dc42HeaderBytes);
        _tags?.CopyTo(file, Dc42HeaderBytes + _data.Length);
        return file;
    }

    /// <summary>
    /// Replaces a sector and its tag; the tag of an image without a tag area is dropped. Returns false and leaves the
    /// medium untouched while <see cref="WriteProtected"/> is set. Marks the image dirty only if something differs.
    /// </summary>
    public bool SetSector(int track, int side, int sector, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data)
    {
        if (data.Length != SectorBytes || tag.Length != TagBytes) throw new ArgumentException("Sector must be 512 data bytes and 12 tag bytes.");
        int index = SectorIndex(track, side, sector);
        if (WriteProtected) return false;
        Span<byte> target = _data.AsSpan(index * SectorBytes, SectorBytes);
        if (!target.SequenceEqual(data)) { data.CopyTo(target); Dirty = true; }
        if (_tags is null) return true;
        Span<byte> tagTarget = _tags.AsSpan(index * TagBytes, TagBytes);
        if (!tagTarget.SequenceEqual(tag)) { tag.CopyTo(tagTarget); Dirty = true; }
        return true;
    }

    public ReadOnlySpan<byte> GetSectorData(int track, int side, int sector) => _data.AsSpan(SectorIndex(track, side, sector) * SectorBytes, SectorBytes);

    public ReadOnlySpan<byte> GetSectorTag(int track, int side, int sector)
        => _tags is null ? ZeroTag : _tags.AsSpan(SectorIndex(track, side, sector) * TagBytes, TagBytes);

    /// <summary>The same reads addressed by linear sector number (0-799, track-major, then side, then sector).</summary>
    public ReadOnlySpan<byte> GetSectorData(int index)
    {
        ValidateIndex(index);
        return _data.AsSpan(index * SectorBytes, SectorBytes);
    }

    public ReadOnlySpan<byte> GetSectorTag(int index)
    {
        ValidateIndex(index);
        return _tags is null ? ZeroTag : _tags.AsSpan(index * TagBytes, TagBytes);
    }

    private static int SectorIndex(int track, int side, int sector)
    {
        if ((uint)track >= Tracks) throw new ArgumentOutOfRangeException(nameof(track));
        if ((uint)side >= Sides) throw new ArgumentOutOfRangeException(nameof(side));
        if ((uint)sector >= SectorsPerTrack) throw new ArgumentOutOfRangeException(nameof(sector));
        return (track * Sides + side) * SectorsPerTrack + sector;
    }

    private static void ValidateIndex(int index)
    {
        if ((uint)index >= SectorCount) throw new ArgumentOutOfRangeException(nameof(index));
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (int i = 0; i + 1 < data.Length; i += 2) sum = BitOperations.RotateRight(sum + BinaryPrimitives.ReadUInt16BigEndian(data[i..]), 1);
        return sum;
    }
}
