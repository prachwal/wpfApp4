using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Atari800;

internal sealed class AtariAtrDiskImage : IDiskImage
{
    private string _path;
    private MediaFileVersion? _version;
    private readonly byte[] _contents;
    private bool _backupCreated;

    private AtariAtrDiskImage(string path, byte[] contents, int sectorSize, int sectorCount)
    {
        _path = path;
        _contents = contents;
        SectorSize = sectorSize;
        SectorCount = sectorCount;
        Format = new FloppyFormat("atari-atr", $"Atari ATR ({sectorSize} B/sector, {sectorCount} sectors)",
            new DiskGeometry((sectorCount + 17) / 18, 1, 18, 128), "*.atr", contents.Length);
    }

    public int SectorSize { get; }
    public int SectorCount { get; }
    public int Tracks => (SectorCount + 17) / 18;
    public int Sides => 1;
    public int SectorsPerTrack => 18;
    public bool IsWritable { get; private set; }
    public FloppyFormat Format { get; }

    public static AtariAtrDiskImage Open(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var contents = File.ReadAllBytes(fullPath);
        if (contents.Length < 16 || contents[0] != 0x96 || contents[1] != 0x02)
            throw new InvalidDataException("Obraz nie ma prawidłowego nagłówka ATR Atari.");

        var sectorSize = contents[4] | contents[5] << 8;
        var dataLength = contents.Length - 16;
        var paragraphs = contents[2] | contents[3] << 8 | contents[6] << 16;
        if (paragraphs * 16 != dataLength || sectorSize is not (128 or 256))
            throw new InvalidDataException("Nieobsługiwany lub uszkodzony obraz ATR Atari.");

        var sectorCount = sectorSize == 128
            ? dataLength / 128
            : dataLength >= 384 && (dataLength - 384) % 256 == 0 ? 3 + (dataLength - 384) / 256 : 0;
        if (sectorCount == 0 || sectorCount > 720)
            throw new InvalidDataException("Obraz ATR przekracza pojemność stacji Atari 810.");

        var image = new AtariAtrDiskImage(fullPath, contents, sectorSize, sectorCount) { IsWritable = writable };
        image._backupCreated = File.Exists(fullPath + ".bak");
        image._version = writable ? MediaFileVersion.Of(fullPath) : null;
        return image;
    }

    public ReadOnlyMemory<byte> ReadSector(int sector)
    {
        var (offset, length) = GetSectorRange(sector);
        return _contents.AsMemory(offset, length);
    }

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(side, 0);
        return ReadSector(track * SectorsPerTrack + sector);
    }

    public void WriteSector(int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Obraz ATR jest tylko do odczytu.");
        var (offset, length) = GetSectorRange(sector);
        if (data.Length != length) throw new ArgumentException("Rozmiar danych nie pasuje do sektora ATR.", nameof(data));
        WriteToFile(offset, data);
        data.CopyTo(_contents.AsSpan(offset, length));
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(side, 0);
        WriteSector(track * SectorsPerTrack + sector, data);
    }

    public void FormatDisk()
    {
        if (!IsWritable) throw new InvalidOperationException("Obraz ATR jest tylko do odczytu.");
        if (SectorSize != 128) throw new InvalidOperationException("Stacja Atari 810 obsługuje format 128 B/sektor.");
        var blank = new byte[_contents.Length - 16];
        WriteToFile(16, blank);
        blank.CopyTo(_contents.AsSpan(16));
    }

    public string FilePath => _path;

    private void WriteToFile(int offset, ReadOnlySpan<byte> data)
    {
        var target = _version!.PathToWrite(_path);
        if (target != _path) File.WriteAllBytes(target, _contents); // the new file starts as the drive's disk
        else EnsureBackup();
        using (var stream = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            stream.Position = offset;
            stream.Write(data);
        }
        _version.Wrote(_path, target);
        _path = target;
    }

    private void EnsureBackup()
    {
        if (_backupCreated) return;
        File.Copy(_path, _path + ".bak");
        _backupCreated = true;
    }

    private (int Offset, int Length) GetSectorRange(int sector)
    {
        if (sector is < 1 || sector > SectorCount) throw new ArgumentOutOfRangeException(nameof(sector));
        var length = SectorSize == 256 && sector > 3 ? 256 : 128;
        var offset = 16 + (SectorSize == 256 && sector > 3 ? 384 + (sector - 4) * 256 : (sector - 1) * 128);
        return (offset, length);
    }
}
