using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Obraz dysku twardego adresowany sektorami LBA; geometria CHS służy tylko do translacji i opisu.</summary>
public interface IHardDiskImage : IDisposable
{
    int Cylinders { get; }
    int Heads { get; }
    int SectorsPerTrack { get; }
    long TotalSectors { get; }
    bool IsWritable { get; }
    void ReadSector(long lba, Span<byte> destination);
    void WriteSector(long lba, ReadOnlySpan<byte> source);
}

/// <summary>
/// Surowy obraz (sektory kolejno od LBA 0); zapisy idą do pliku od razu. Obraz zapisywalny pilnuje, czy plik nie zmienił się
/// na zewnątrz: przed zapisem pyta <see cref="MediaFileVersion.PathToWrite"/>, a zmieniony plik zostaje nietknięty (kopia z
/// tą samą zawartością trafia do pliku <c>.conflict-*</c>).
/// </summary>
public sealed class RawHardDiskImage : IHardDiskImage
{
    public const int SectorSize = 512;

    // Translacje sprawdzane po kolei: pierwsza, w której rozmiar pliku jest wielokrotnością cylindra (limit BIOS: 1024 cylindry).
    private static readonly (int Heads, int Sectors)[] Translations = [(16, 63), (4, 17), (2, 9), (2, 18), (4, 32), (8, 32), (16, 32)];

    private FileStream _stream;
    private string _path;
    private readonly MediaFileVersion? _version;

    private RawHardDiskImage(FileStream stream, string path, int cylinders, int heads, int sectors, bool writable, MediaFileVersion? version)
    {
        _stream = stream; _path = path; Cylinders = cylinders; Heads = heads; SectorsPerTrack = sectors; IsWritable = writable; _version = version;
    }

    public int Cylinders { get; }
    public int Heads { get; }
    public int SectorsPerTrack { get; }
    public long TotalSectors => (long)Cylinders * Heads * SectorsPerTrack;
    public bool IsWritable { get; }

    /// <summary>The file behind the image; it moves when the image carries on in a new file after an outside change.</summary>
    public string FilePath => _path;

    public static RawHardDiskImage Open(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var stream = new FileStream(fullPath, FileMode.Open, writable ? FileAccess.ReadWrite : FileAccess.Read, FileShare.Read);
        try
        {
            var (cylinders, heads, sectors) = DetectGeometry(stream.Length);
            return new RawHardDiskImage(stream, fullPath, cylinders, heads, sectors, writable, writable ? MediaFileVersion.Of(fullPath) : null);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Wybiera geometrię CHS z rozmiaru pliku; ostatnia, niepełna ścieżka/cylinder jest pomijana tylko w translacji domyślnej 16/63.</summary>
    public static (int Cylinders, int Heads, int Sectors) DetectGeometry(long length)
    {
        if (length < SectorSize || length % SectorSize != 0)
            throw new InvalidDataException($"Rozmiar obrazu dysku ({length} B) musi być wielokrotnością {SectorSize} B.");
        var sectors = length / SectorSize;
        foreach (var (heads, perTrack) in Translations)
        {
            var perCylinder = (long)heads * perTrack;
            if (sectors % perCylinder == 0 && sectors / perCylinder is >= 1 and <= 1024)
                return ((int)(sectors / perCylinder), heads, perTrack);
        }
        var fallbackCylinders = Math.Min(1024, sectors / (16 * 63));
        if (fallbackCylinders < 1)
            throw new InvalidDataException($"Obraz dysku ({length} B) jest zbyt mały lub ma nietypowy rozmiar; nie dobrano geometrii CHS.");
        return ((int)fallbackCylinders, 16, 63);
    }

    public void ReadSector(long lba, Span<byte> destination)
    {
        if ((ulong)lba >= (ulong)TotalSectors) throw new ArgumentOutOfRangeException(nameof(lba));
        RandomAccess.Read(_stream.SafeFileHandle, destination[..SectorSize], lba * SectorSize);
    }

    // perf-todo: one FileInfo stat per sector write (MediaFileVersion); not measured, cheap next to the disk write itself.
    public void WriteSector(long lba, ReadOnlySpan<byte> source)
    {
        if (!IsWritable) throw new InvalidOperationException("Obraz dysku jest otwarty tylko do odczytu.");
        if ((ulong)lba >= (ulong)TotalSectors) throw new ArgumentOutOfRangeException(nameof(lba));
        if (_version is not null) MoveIfChangedOutside(_version);
        RandomAccess.Write(_stream.SafeFileHandle, source[..SectorSize], lba * SectorSize);
        _version?.Wrote(_path, _path);
    }

    // The file is the drive's own copy, so a new file gets all of it, the writes of this drive included.
    private void MoveIfChangedOutside(MediaFileVersion version)
    {
        var target = version.PathToWrite(_path);
        if (target == _path) return;
        _stream.Dispose();
        File.Copy(_path, target);
        _stream = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        version.Wrote(_path, target);
        _path = target;
    }

    public void Dispose() => _stream.Dispose();
}
