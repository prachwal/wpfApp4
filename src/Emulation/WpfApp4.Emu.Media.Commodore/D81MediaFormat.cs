using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>Read-only directory and sector browser for standard 1581 D81 images.</summary>
public sealed class D81MediaFormat : IMediaFormat
{
    private const int Size = 819_200;
    public string Id => "d81";
    public string Name => "D81 (1581)";
    public string System => "Commodore 128/1581";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".d81"];
    public int Probe(string fileName, ReadOnlySpan<byte> data) => data.Length == Size && fileName.EndsWith(".d81", StringComparison.OrdinalIgnoreCase) ? 95 : 0;
    public IMediaImage Open(string fileName, byte[] data) => data.Length == Size ? new D81Media(data) : throw new InvalidDataException("Obraz D81 musi mieć 800 KiB.");
}

internal sealed class D81Media : IMediaImage
{
    private const int SectorSize = 256;
    private readonly byte[] _data;
    private readonly SectorInfo[] _map = new SectorInfo[80 * 40];
    private readonly List<MediaEntry> _entries = [];
    private readonly List<byte[]> _files = [];
    private readonly List<List<int>> _chains = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];

    public D81Media(byte[] data)
    {
        _data = data;
        Array.Fill(_map, new SectorInfo(SectorState.Unknown));
        Title = Petscii.Name(Sector(40, 1).Slice(4, 16));
        _map[Index(40, 1)] = new SectorInfo(SectorState.System, Note: "BAM / nagłówek");
        ReadDirectory();
        _properties.Add(new("Plików", _entries.Count.ToString(global::System.Globalization.CultureInfo.InvariantCulture)));
    }

    public string FormatName => "D81";
    public string System => "Commodore 128/1581";
    public string Title { get; }
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties => _properties;
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry { get; } = new(80, 1, SectorSize, (_, _) => 40, FirstTrack: 1);
    public IReadOnlyList<TapeSegment> Segments { get; } = [];
    public SectorInfo GetSector(int side, int track, int sector) => side == 0 && track is >= 1 and <= 80 && sector is >= 0 and < 40 ? _map[Index(track, sector)] : new(SectorState.Unknown);
    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => side == 0 && track is >= 1 and <= 80 && sector is >= 0 and < 40 ? _data.AsMemory(Index(track, sector) * SectorSize, SectorSize) : default;
    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => (uint)entry.Index < (uint)_chains.Count ? _chains[entry.Index].Select(static i => (0, i / 40 + 1, i % 40)).ToArray() : [];
    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => (uint)entry.Index < (uint)_files.Count ? _files[entry.Index] : default;
    public MediaPreview Preview(MediaEntry entry) => new($"{entry.Name} ({entry.Type}, {entry.Size} B)", string.Empty, string.Empty, ReadEntry(entry));

    private static int Index(int track, int sector) => (track - 1) * 40 + sector;
    private ReadOnlySpan<byte> Sector(int track, int sector) => _data.AsSpan(Index(track, sector) * SectorSize, SectorSize);

    private void ReadDirectory()
    {
        var track = 40;
        var sector = 3;
        var visited = new HashSet<int>();
        while (track != 0 && visited.Add(Index(track, sector)))
        {
            if (track is < 1 or > 80 || sector is < 0 or >= 40) break;
            var directory = Sector(track, sector);
            _map[Index(track, sector)] = new SectorInfo(SectorState.System, Note: "katalog");
            for (var slot = 0; slot < 8; slot++)
            {
                var item = directory.Slice(slot * 32, 32);
                if (item[2] == 0) continue;
                var name = Petscii.Name(item.Slice(5, 16)).TrimEnd('·', ' ');
                var type = item[2] & 0x0F;
                var blocks = item[30] | (item[31] << 8);
                var index = _entries.Count;
                var content = Array.Empty<byte>();
                var chain = type == 0 ? [] : ReadChain(item[3], item[4], index, out content);
                _entries.Add(new MediaEntry(index, name, type switch { 1 => "SEQ", 2 => "PRG", 3 => "USR", 4 => "REL", _ => "DEL" }, content.Length, $"{blocks} bloków"));
                _files.Add(content);
                _chains.Add(chain);
            }
            track = directory[0];
            sector = directory[1];
        }
    }

    private List<int> ReadChain(int track, int sector, int entryIndex, out byte[] content)
    {
        var chain = new List<int>();
        var bytes = new List<byte>();
        var visited = new HashSet<int>();
        while (track != 0 && track <= 80 && sector < 40 && visited.Add(Index(track, sector)))
        {
            var index = Index(track, sector);
            var block = Sector(track, sector);
            chain.Add(index);
            _map[index] = new SectorInfo(SectorState.Used, entryIndex);
            var last = block[0] == 0;
            bytes.AddRange(block.Slice(2, last ? Math.Max(block[1] - 1, 0) : 254).ToArray());
            track = block[0]; sector = block[1];
        }
        content = [.. bytes];
        return chain;
    }
}
