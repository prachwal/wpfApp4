using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>Flat image, ordered track-major, then side, then contiguous sector IDs.</summary>
public sealed class RawDiskImage : IDiskImage
{
    private string _path;
    private MediaFileVersion? _version;
    private bool _writable;
    private readonly byte[] _contents;
    private bool _backupCreated;

    private RawDiskImage(string path, DiskGeometry geometry, bool writable, byte[] contents)
    {
        _path = path; _writable = writable; _contents = contents;
        _backupCreated = File.Exists(path + ".bak");
        Tracks = geometry.Tracks; Sides = geometry.Sides; SectorsPerTrack = geometry.SectorsPerTrack; SectorSize = geometry.SectorSize; FirstSector = geometry.FirstSector;
    }

    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack { get; }
    public int SectorSize { get; }
    public int FirstSector { get; }
    public bool IsWritable => _writable;
    public string FilePath => _path;

    /// <summary>Changes write protection without replacing the mounted contents.</summary>
    public void SetWritable(bool writable) => _writable = writable;

    public static RawDiskImage Open(string path, DiskGeometry geometry, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (geometry.Tracks <= 0 || geometry.Sides <= 0 || geometry.SectorsPerTrack <= 0 || geometry.SectorSize <= 0 || geometry.FirstSector < 0 || geometry.FirstSector + (long)geometry.SectorsPerTrack > 256)
            throw new ArgumentOutOfRangeException(nameof(geometry), "Geometria obrazu musi mieć dodatnie wymiary.");
        long expectedLength;
        try { expectedLength = checked((long)geometry.Tracks * geometry.Sides * geometry.SectorsPerTrack * geometry.SectorSize); }
        catch (OverflowException)
        { throw new ArgumentOutOfRangeException(nameof(geometry), geometry, "Rozmiar obrazu wynikający z geometrii przekracza obsługiwany zakres."); }
        if (expectedLength > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(geometry), "Obraz RAW jest przechowywany w jednej tablicy bajtów i przekracza jej maksymalny rozmiar.");
        var fullPath = Path.GetFullPath(path);
        byte[] contents;
        using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length != expectedLength)
                throw new InvalidDataException($"Obraz ma {stream.Length} B, geometria wymaga {expectedLength} B.");
            contents = new byte[(int)expectedLength];
            try { stream.ReadExactly(contents); }
            catch (EndOfStreamException exception)
            { throw new InvalidDataException($"Obraz zmienił się podczas odczytu; oczekiwano {expectedLength} B.", exception); }
            if (stream.ReadByte() != -1)
                throw new InvalidDataException($"Obraz przekroczył oczekiwany rozmiar {expectedLength} B podczas odczytu.");
        }
        return new RawDiskImage(fullPath, geometry, writable, contents)
        {
            _version = MediaFileVersion.Of(fullPath),
        };
    }

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        var offset = GetOffset(track, side, sector);
        return _contents.AsMemory(offset, SectorSize);
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!_writable) throw new InvalidOperationException("Obraz dysku jest otwarty tylko do odczytu.");
        if (data.Length != SectorSize) throw new ArgumentException($"Sektor musi mieć dokładnie {SectorSize} B.", nameof(data));
        var offset = GetOffset(track, side, sector);
        var target = _version!.PathToWrite(_path);
        if (target != _path) File.WriteAllBytes(target, _contents); // the new file starts as the drive's disk
        else if (!_backupCreated)
        {
            File.Copy(_path, _path + ".bak");
            _backupCreated = true;
        }
        using (var stream = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            var expectedLength = (long)Tracks * Sides * SectorsPerTrack * SectorSize;
            if (stream.Length != expectedLength)
                throw new IOException($"Obraz zmienił rozmiar: {stream.Length} B, geometria wymaga {expectedLength} B.");
            stream.Position = offset;
            stream.Write(data);
            stream.Flush();
        }
        _version.Wrote(_path, target);
        _path = target;
        data.CopyTo(_contents.AsSpan(offset, SectorSize));
    }

    private int GetOffset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks) throw new ArgumentOutOfRangeException(nameof(track));
        if ((uint)side >= Sides) throw new ArgumentOutOfRangeException(nameof(side));
        if (sector < FirstSector || sector >= FirstSector + SectorsPerTrack) throw new ArgumentOutOfRangeException(nameof(sector));
        return checked(((track * Sides + side) * SectorsPerTrack + sector - FirstSector) * SectorSize);
    }
}
