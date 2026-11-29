using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

public sealed class D80Image : ICbmDosImage
{
    public const int SectorSize = 256;
    public const int FileSize = 533_248;

    private readonly byte[] _data;

    private D80Image(byte[] data) => _data = data;

    public static D80Image Load(string path) => Load(File.ReadAllBytes(path));

    public static D80Image Load(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length != FileSize)
            throw new InvalidDataException($"D80 image must be {FileSize} bytes, got {data.Length}.");
        return new D80Image((byte[])data.Clone());
    }

    public IReadOnlyList<D64Image.Entry> DirectoryEntries()
    {
        var entries = new List<D64Image.Entry>();
        var visited = new HashSet<(int Track, int Sector)>();
        var track = 39;
        var sector = 1;

        while (track > 0 && visited.Add((track, sector)))
        {
            var offset = TrackSectorToOffset(track, sector);
            var nextTrack = _data[offset];
            var nextSector = _data[offset + 1];

            for (var index = 0; index < 8; index++)
            {
                var entryOffset = offset + index * 32;
                var fileType = _data[entryOffset + 2];
                var typeValue = fileType & 0x0F;
                if (typeValue is 0 or > 4) continue;

                var name = _data.AsSpan(entryOffset + 5, 16).ToArray().TakeWhile(static value => value != 0xA0).ToArray();
                var size = _data[entryOffset + 30] | (_data[entryOffset + 31] << 8);
                entries.Add(new D64Image.Entry(name, size, _data[entryOffset + 3], _data[entryOffset + 4], (D64Image.FileType)typeValue));
            }

            track = nextTrack;
            sector = nextSector;
        }

        return entries;
    }

    public byte[] ReadFile(D64Image.Entry entry)
    {
        using var output = new MemoryStream();
        int track = entry.Track;
        int sector = entry.Sector;
        var visited = new HashSet<(int Track, int Sector)>();

        while (track > 0 && visited.Add((track, sector)))
        {
            var offset = TrackSectorToOffset(track, sector);
            var nextTrack = _data[offset];
            var nextSector = _data[offset + 1];
            output.Write(_data, offset + 2, 254);

            if (nextTrack == 0)
            {
                var finalLength = nextSector == 0 ? 254 : nextSector - 1;
                output.SetLength(output.Length - 254 + finalLength);
                return output.ToArray();
            }

            track = nextTrack;
            sector = nextSector;
        }

        return output.ToArray();
    }

    public byte[] DirectoryListing()
    {
        var header = TrackSectorToOffset(39, 0);
        return D64Image.BuildDirectoryListing(_data.AsSpan(header + 6, 16), _data.AsSpan(header + 0x18, 5), DirectoryEntries(), FreeBlocks());
    }

    // BAM 8050: dwa bloki na ścieżce 38, po 5 bajtów na ścieżkę; ścieżka katalogu (39) nie liczy się do wolnych bloków.
    private int FreeBlocks()
    {
        var free = 0;
        var firstBam = TrackSectorToOffset(38, 0);
        var secondBam = TrackSectorToOffset(38, 3);
        for (var track = 1; track <= 50; track++) free += track == 39 ? 0 : _data[firstBam + 6 + (track - 1) * 5];
        for (var track = 51; track <= 77; track++) free += _data[secondBam + 6 + (track - 51) * 5];
        return free;
    }

    public static int TrackSectorToOffset(int track, int sector)
    {
        // Błędne wskaźniki z uszkodzonego obrazu to błąd dysku, nie błąd programu.
        if (track is < 1 or > 77) throw new InvalidDataException($"Track {track} is outside the D80 image.");
        var sectors = SectorsPerTrack(track);
        if (sector < 0 || sector >= sectors) throw new InvalidDataException($"Sector {track}/{sector} is outside the D80 image.");

        var sectorIndex = 0;
        for (var current = 1; current < track; current++) sectorIndex += SectorsPerTrack(current);
        return sectorIndex * SectorSize + sector * SectorSize;
    }

    private static int SectorsPerTrack(int track) => track switch
    {
        <= 39 => 29,
        <= 53 => 27,
        <= 64 => 25,
        _ => 23
    };
}
