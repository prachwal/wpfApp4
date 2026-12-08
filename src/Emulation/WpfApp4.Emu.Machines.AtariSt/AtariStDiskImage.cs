using System.Buffers.Binary;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.AtariSt;

/// <summary>Sector-level ST or MSA floppy image. Host persistence is owned by the module session.</summary>
public sealed class AtariStDiskImage : IDiskImage
{
    private readonly byte[] _contents;
    private bool _dirty;
    private AtariStDiskImage(DiskGeometry geometry, byte[] contents, bool writable)
    { Tracks = geometry.Tracks; Sides = geometry.Sides; SectorsPerTrack = geometry.SectorsPerTrack; SectorSize = geometry.SectorSize; FirstSector = 1; _contents = contents; IsWritable = writable; }
    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack { get; }
    public int SectorSize { get; }
    public int FirstSector { get; }
    public bool IsWritable { get; }
    public bool Dirty => _dirty;

    public static AtariStDiskImage Open(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = File.ReadAllBytes(path);
        return Open(bytes, Path.GetExtension(path), writable);
    }

    public static AtariStDiskImage Open(ReadOnlySpan<byte> bytes, string extension, bool writable) =>
        extension.Equals(".msa", StringComparison.OrdinalIgnoreCase) ? ReadMsa(bytes.ToArray(), writable) : ReadSt(bytes.ToArray(), writable);

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _contents.AsMemory(GetOffset(track, side, sector), SectorSize);
    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("The image is read-only.");
        if (data.Length != SectorSize) throw new ArgumentException("Sector must be 512 bytes.", nameof(data));
        data.CopyTo(_contents.AsSpan(GetOffset(track, side, sector), SectorSize));
        _dirty = true;
    }
    public byte[] Export(string extension) => extension.Equals(".msa", StringComparison.OrdinalIgnoreCase) ? WriteMsa() : (byte[])_contents.Clone();
    public void MarkSaved() => _dirty = false;

    private static AtariStDiskImage ReadSt(byte[] bytes, bool writable)
    {
        foreach (var geometry in new[] { new DiskGeometry(80, 2, 9, 512), new DiskGeometry(80, 1, 9, 512), new DiskGeometry(40, 2, 9, 512), new DiskGeometry(40, 1, 9, 512), new DiskGeometry(80, 2, 10, 512), new DiskGeometry(80, 2, 18, 512) })
            if (bytes.Length == (long)geometry.Tracks * geometry.Sides * geometry.SectorsPerTrack * geometry.SectorSize) return new(geometry, bytes, writable);
        throw new InvalidDataException("Unsupported ST image length or geometry.");
    }

    private static AtariStDiskImage ReadMsa(byte[] bytes, bool writable)
    {
        if (bytes.Length < 10 || ReadWord(bytes, 0) != 0x0E0F) throw new InvalidDataException("Invalid MSA header marker.");
        var sectors = ReadWord(bytes, 2); var sides = ReadWord(bytes, 4) + 1; var first = ReadWord(bytes, 6); var last = ReadWord(bytes, 8);
        if (sectors is < 1 or > 18 || sides is < 1 or > 2 || first != 0 || last < first || last > 79) throw new InvalidDataException("Unsupported MSA geometry; image must begin at track 0.");
        var tracks = last - first + 1; var trackBytes = sectors * 512;
        var image = new byte[tracks * sides * trackBytes]; var position = 10;
        for (var track = 0; track < tracks; track++)
        for (var side = 0; side < sides; side++)
        {
            if (position + 2 > bytes.Length) throw new InvalidDataException("MSA track length is truncated.");
            var length = ReadWord(bytes, position); position += 2;
            if (length == 0 || position + length > bytes.Length) throw new InvalidDataException("MSA track payload is out of bounds.");
            var sourceEnd = position + length; var dest = (track * sides + side) * trackBytes; var destEnd = dest + trackBytes;
            if (length == trackBytes) { bytes.AsSpan(position, length).CopyTo(image.AsSpan(dest, trackBytes)); position += length; continue; }
            while (position < sourceEnd && dest < destEnd)
            {
                var value = bytes[position++];
                if (value != 0xE5) { image[dest++] = value; continue; }
                if (position + 3 > sourceEnd) throw new InvalidDataException("Truncated MSA RLE run.");
                var repeated = bytes[position++]; var count = ReadWord(bytes, position); position += 2;
                if (count == 0 || dest + count > destEnd) throw new InvalidDataException("MSA RLE run exceeds its track.");
                image.AsSpan(dest, count).Fill(repeated); dest += count;
            }
            if (position != sourceEnd || dest != destEnd) throw new InvalidDataException("MSA track does not decode to its declared geometry.");
        }
        if (position != bytes.Length) throw new InvalidDataException("MSA image contains trailing data.");
        return new(new DiskGeometry(tracks, sides, sectors, 512), image, writable);
    }

    private byte[] WriteMsa()
    {
        using var stream = new MemoryStream();
        WriteWord(stream, 0x0E0F); WriteWord(stream, SectorsPerTrack); WriteWord(stream, Sides - 1); WriteWord(stream, 0); WriteWord(stream, Tracks - 1);
        var trackBytes = SectorsPerTrack * SectorSize;
        for (var track = 0; track < Tracks; track++)
        for (var side = 0; side < Sides; side++)
        {
            var data = _contents.AsSpan((track * Sides + side) * trackBytes, trackBytes);
            using var compressed = new MemoryStream();
            for (var index = 0; index < data.Length;)
            {
                var value = data[index]; var run = 1;
                while (index + run < data.Length && data[index + run] == value && run < ushort.MaxValue) run++;
                if (run >= 4 || (value == 0xE5 && run >= 2))
                { compressed.WriteByte(0xE5); compressed.WriteByte(value); WriteWord(compressed, run); index += run; }
                else { for (var i = 0; i < run; i++) { if (value == 0xE5) { compressed.WriteByte(0xE5); compressed.WriteByte(0xE5); WriteWord(compressed, 1); } else compressed.WriteByte(value); } index += run; }
            }
            var payload = compressed.Length < data.Length ? compressed.ToArray() : data.ToArray();
            WriteWord(stream, payload.Length); stream.Write(payload);
        }
        return stream.ToArray();
    }

    private int GetOffset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks || (uint)side >= Sides || sector < 1 || sector > SectorsPerTrack) throw new ArgumentOutOfRangeException(nameof(track));
        return ((track * Sides + side) * SectorsPerTrack + sector - 1) * SectorSize;
    }
    private static ushort ReadWord(byte[] bytes, int position) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position, 2));
    private static void WriteWord(Stream stream, int value) { stream.WriteByte((byte)(value >> 8)); stream.WriteByte((byte)value); }
}
