using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// A TR-DOS .trd image: 256-byte sectors, 16 per track, stored track by track with both sides together.
/// Images are often cut after the last used sector; the rest reads as zeros.
/// </summary>
public sealed class ZxTrdImage : IDiskImage
{
    private const int Sectors = 16;
    private const int BytesPerSector = 256;
    private const int DiskTypeOffset = (8 * BytesPerSector) + 0xE3;
    private const int InfoSectorEnd = 9 * BytesPerSector;

    private readonly byte[] _contents;

    private ZxTrdImage(int tracks, int sides, byte[] contents, bool writable)
    {
        Tracks = tracks;
        Sides = sides;
        _contents = contents;
        IsWritable = writable;
    }

    public int Tracks { get; }

    public int Sides { get; }

    public int SectorsPerTrack => Sectors;

    public int SectorSize => BytesPerSector;

    public bool IsWritable { get; }
    public bool IsModified { get; private set; }
    public byte[] ToImage() => (byte[])_contents.Clone();
    public void MarkSaved() => IsModified = false;

    public static ZxTrdImage Load(ReadOnlySpan<byte> image, bool writable = false)
    {
        if (image.Length < InfoSectorEnd || image.Length % BytesPerSector != 0)
        {
            throw new InvalidDataException($"A .trd image is made of {BytesPerSector}-byte sectors and holds at least 9 of them; got {image.Length} bytes.");
        }

        (int tracks, int sides) = image[DiskTypeOffset] switch
        {
            0x16 => (80, 2),
            0x17 => (40, 2),
            0x18 => (80, 1),
            0x19 => (40, 1),
            byte other => throw new InvalidDataException($"Not a TR-DOS disk: unknown disk type 0x{other:X2}."),
        };

        byte[] contents = new byte[tracks * sides * Sectors * BytesPerSector];
        if (image.Length > contents.Length)
        {
            throw new InvalidDataException($"The .trd image is longer than its disk type allows ({image.Length} > {contents.Length} bytes).");
        }

        image.CopyTo(contents);
        return new ZxTrdImage(tracks, sides, contents, writable);
    }

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)track, (uint)Tracks, nameof(track));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)side, (uint)Sides, nameof(side));
        ArgumentOutOfRangeException.ThrowIfLessThan(sector, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sector, Sectors);
        return _contents.AsMemory(((((track * Sides) + side) * Sectors) + sector - 1) * BytesPerSector, BytesPerSector);
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("TR-DOS image is read-only.");
        if (data.Length != BytesPerSector) throw new ArgumentException("A sector must contain 256 bytes.", nameof(data));
        _ = ReadSector(track, side, sector); // validate the sector address
        int offset = ((((track * Sides) + side) * Sectors) + sector - 1) * BytesPerSector;
        data.CopyTo(_contents.AsSpan(offset, BytesPerSector));
        IsModified = true;
    }
}
