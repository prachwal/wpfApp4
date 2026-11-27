using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

public sealed class D71MediaFormat : IMediaFormat
{
    public string Id => "d71";
    public string Name => "D71 (1571)";
    public string System => "Commodore 128/1571";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".d71"];
    public int Probe(string fileName, ReadOnlySpan<byte> data) => data.Length is 349_696 or 351_062
        ? fileName.EndsWith(".d71", StringComparison.OrdinalIgnoreCase) ? 95 : 40
        : 0;
    public IMediaImage Open(string fileName, byte[] data) => Probe(fileName, data) != 0 ? new D71Media(data) : throw new InvalidDataException("Nieprawidłowy rozmiar obrazu D71.");
}

internal sealed class D71Media : IMediaImage
{
    private const int SideSize = 174_848;
    private const int SectorSize = 256;
    private readonly byte[] _data;
    private readonly int[] _offsets = new int[36];
    private readonly SectorInfo[][][] _map = new SectorInfo[2][][];
    private readonly List<MediaEntry> _entries = [];
    private readonly List<byte[]> _files = [];
    private readonly List<List<(int Side, int Track, int Sector)>> _chains = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];

    public D71Media(byte[] data)
    {
        _data = data;
        for (var track = 1; track <= 35; track++) _offsets[track] = _offsets[track - 1] + D64Media.SectorsIn(track) * SectorSize;
        for (var side = 0; side < 2; side++)
        {
            _map[side] = new SectorInfo[36][];
            for (var track = 1; track <= 35; track++)
            {
                _map[side][track] = new SectorInfo[D64Media.SectorsIn(track)];
                Array.Fill(_map[side][track], new SectorInfo(SectorState.Free));
            }
        }
        Title = Petscii.Name(Sector(0, 18, 0).Slice(0x90, 16));
        var bam = Sector(0, 18, 0);
        for (var track = 1; track <= 35; track++)
        {
            for (var sector = 0; sector < D64Media.SectorsIn(track); sector++)
            {
                var bitmap = bam[track * 4 + 1 + sector / 8];
                _map[0][track][sector] = new SectorInfo((bitmap & (1 << (sector % 8))) != 0 ? SectorState.Free : SectorState.Used, Note: "BAM");
            }
        }
        var bamSide2 = Sector(1, 18, 0);
        for (var track = 1; track <= 35; track++)
        {
            for (var sector = 0; sector < D64Media.SectorsIn(track); sector++)
            {
                var bitmap = bamSide2[track * 4 + 1 + sector / 8];
                _map[1][track][sector] = new SectorInfo((bitmap & (1 << (sector % 8))) != 0 ? SectorState.Free : SectorState.Used, Note: "BAM strony 2");
            }
        }
        _map[0][18][0] = new SectorInfo(SectorState.System, Note: "BAM / nagłówek");
        _map[1][18][0] = new SectorInfo(SectorState.System, Note: "BAM strony 2");
        _properties.Add(new("Nazwa", Title));
        _properties.Add(new("Ścieżki", "35 × 2 strony"));
        ReadDirectory();
    }

    public string FormatName => "D71";
    public string System => "Commodore 128/1571";
    public string Title { get; }
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties => _properties;
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry { get; } = new(35, 2, SectorSize, (_, track) => D64Media.SectorsIn(track), FirstTrack: 1);
    public IReadOnlyList<TapeSegment> Segments { get; } = [];
    public SectorInfo GetSector(int side, int track, int sector) => side is >= 0 and < 2 && track is >= 1 and <= 35 && sector >= 0 && sector < D64Media.SectorsIn(track) ? _map[side][track][sector] : new(SectorState.Unknown);
    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => side is >= 0 and < 2 && track is >= 1 and <= 35 && sector >= 0 && sector < D64Media.SectorsIn(track) ? _data.AsMemory(side * SideSize + _offsets[track - 1] + sector * SectorSize, SectorSize) : default;
    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => (uint)entry.Index < (uint)_chains.Count ? _chains[entry.Index] : [];
    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => (uint)entry.Index < (uint)_files.Count ? _files[entry.Index] : default;
    public MediaPreview Preview(MediaEntry entry) => new($"{entry.Name} ({entry.Type}, {entry.Size} B)", string.Empty, string.Empty, ReadEntry(entry));

    private ReadOnlySpan<byte> Sector(int side, int track, int sector) => ReadSector(side, track, sector).Span;

    private void ReadDirectory()
    {
        var track = 18;
        var sector = 1;
        var visited = new HashSet<(int, int)>();
        while (track != 0 && visited.Add((track, sector)))
        {
            var block = Sector(0, track, sector);
            if (block.IsEmpty) break;
            _map[0][track][sector] = new SectorInfo(SectorState.System, Note: "katalog");
            for (var slot = 0; slot < 8; slot++)
            {
                var item = block.Slice(slot * 32, 32);
                if (item[2] == 0) continue;
                var index = _entries.Count;
                var type = item[2] & 0x0F;
                var name = Petscii.Name(item.Slice(5, 16));
                var content = Array.Empty<byte>();
                var chain = type == 0 ? [] : ReadChain(item[3], item[4], index, out content);
                _entries.Add(new MediaEntry(index, name, type switch { 1 => "SEQ", 2 => "PRG", 3 => "USR", 4 => "REL", _ => "DEL" }, content.Length, $"{item[30] | item[31] << 8} bloków"));
                _files.Add(content);
                _chains.Add(chain);
            }
            track = block[0]; sector = block[1];
        }
        _properties.Add(new("Plików", _entries.Count.ToString(global::System.Globalization.CultureInfo.InvariantCulture)));
    }

    private List<(int Side, int Track, int Sector)> ReadChain(int trackNumber, int sector, int entryIndex, out byte[] content)
    {
        var chain = new List<(int Side, int Track, int Sector)>();
        var bytes = new List<byte>();
        var visited = new HashSet<(int, int)>();
        while (trackNumber != 0 && visited.Add((trackNumber, sector)))
        {
            var side = trackNumber > 35 ? 1 : 0;
            var track = side == 1 ? trackNumber - 35 : trackNumber;
            if (track is < 1 or > 35 || sector < 0 || sector >= D64Media.SectorsIn(track)) break;
            var block = Sector(side, track, sector);
            chain.Add((side, track, sector));
            if (_map[side][track][sector].State != SectorState.System) _map[side][track][sector] = new SectorInfo(SectorState.Used, entryIndex);
            bytes.AddRange(block.Slice(2, block[0] == 0 ? Math.Max(block[1] - 1, 0) : 254).ToArray());
            trackNumber = block[0]; sector = block[1];
        }
        content = [.. bytes];
        return chain;
    }
}
