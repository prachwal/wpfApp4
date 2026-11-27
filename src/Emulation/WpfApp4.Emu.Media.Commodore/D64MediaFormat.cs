using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>Format D64 (stacja 1541): obrazy 35/40 ścieżek, z bajtami błędów lub bez.</summary>
public sealed class D64MediaFormat : IMediaFormat
{
    private static readonly int[] Sizes = [174_848, 175_531, 196_608, 197_376];

    public string Id => "d64";
    public string Name => "D64 (1541)";
    public string System => "Commodore 64/128/VIC-20";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".d64"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (!Sizes.Contains(data.Length)) return 0;
        return fileName.EndsWith(".d64", StringComparison.OrdinalIgnoreCase) ? 95 : data.Length >= 174_848 && data[(17 * 21 + 0) * 256 + 0] == 18 ? 40 : 0;
    }

    public IMediaImage Open(string fileName, byte[] data) => new D64Media(data);
}

/// <summary>Obraz D64 otwarty do przeglądania: katalog (wszystkie typy plików), mapa sektorów z BAM i łańcuchów plików, listing BASIC.</summary>
public sealed class D64Media : IMediaImage
{
    private const int SectorSize = 256;
    private readonly byte[] _data;
    private readonly int[] _trackOffset;
    private readonly int _tracks;
    private readonly bool _hasErrors;
    private readonly SectorInfo[][] _map;
    private readonly List<MediaEntry> _entries = [];
    private readonly List<(byte[] Name, int Type, int Track, int Sector, int Blocks)> _raw = [];
    private readonly List<List<(int, int, int)>> _chains = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];

    public D64Media(byte[] data)
    {
        _data = data;
        _tracks = data.Length >= 196_608 ? 40 : 35;
        _hasErrors = data.Length is 175_531 or 197_376;
        _trackOffset = new int[_tracks + 2];
        for (var track = 1; track <= _tracks; track++) _trackOffset[track + 1] = _trackOffset[track] + (SectorsIn(track) * SectorSize);
        _map = new SectorInfo[_tracks + 1][];
        for (var track = 1; track <= _tracks; track++)
        {
            _map[track] = new SectorInfo[SectorsIn(track)];
            for (var sector = 0; sector < SectorsIn(track); sector++) _map[track][sector] = new SectorInfo(SectorState.Free);
        }

        ApplyBam();
        ReadDirectory();
        ApplyErrors();
        Geometry = new DiskGeometryInfo(_tracks, 1, SectorSize, (_, track) => SectorsIn(track), FirstTrack: 1);
    }

    public string FormatName => "D64";
    public string System => "Commodore 64/128/VIC-20";
    public string Title { get; private set; } = string.Empty;
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties => _properties;
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry { get; }
    public IReadOnlyList<TapeSegment> Segments { get; } = [];

    public static int SectorsIn(int track) => track switch { <= 17 => 21, <= 24 => 19, <= 30 => 18, _ => 17 };

    private ReadOnlySpan<byte> Sector(int track, int sector) =>
        track < 1 || track > _tracks || sector < 0 || sector >= SectorsIn(track) ? default : _data.AsSpan(_trackOffset[track] + (sector * SectorSize), SectorSize);

    public SectorInfo GetSector(int side, int track, int sector) =>
        side == 0 && track >= 1 && track <= _tracks && sector >= 0 && sector < SectorsIn(track) ? _map[track][sector] : new SectorInfo(SectorState.Unknown);

    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) =>
        side != 0 || track < 1 || track > _tracks || sector < 0 || sector >= SectorsIn(track) ? default : _data.AsMemory(_trackOffset[track] + (sector * SectorSize), SectorSize);

    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) =>
        entry.Index < _chains.Count ? [.. _chains[entry.Index].Select(static s => (s.Item1, s.Item2, s.Item3))] : [];

    private void ApplyBam()
    {
        var bam = Sector(18, 0);
        if (bam.IsEmpty) return;
        for (var track = 1; track <= Math.Min(_tracks, 35); track++)
        {
            for (var sector = 0; sector < SectorsIn(track); sector++)
            {
                var bitmap = bam[(track * 4) + 1 + (sector / 8)];
                _map[track][sector] = new SectorInfo((bitmap & (1 << (sector % 8))) != 0 ? SectorState.Free : SectorState.Used, Note: "BAM");
            }
        }

        _map[18][0] = new SectorInfo(SectorState.System, Note: "BAM / nagłówek dysku");
        Title = Petscii.Name(bam.Slice(0x90, 16));
        var free = 0;
        for (var track = 1; track <= Math.Min(_tracks, 35); track++) if (track != 18) free += bam[track * 4];
        _properties.Add(new("Nazwa", Title));
        _properties.Add(new("ID", Petscii.Name(bam.Slice(0xA2, 2))));
        _properties.Add(new("DOS", $"{(char)bam[2]} ({Petscii.Name(bam.Slice(0xA5, 2))})"));
        _properties.Add(new("Wolne bloki", free.ToString(global::System.Globalization.CultureInfo.InvariantCulture)));
        _properties.Add(new("Ścieżki", _tracks.ToString(global::System.Globalization.CultureInfo.InvariantCulture)));
        _properties.Add(new("Bajty błędów", _hasErrors ? "tak" : "nie"));
    }

    private void ReadDirectory()
    {
        int track = 18, sector = 1;
        var visited = new HashSet<(int, int)>();
        while (track != 0 && visited.Add((track, sector)))
        {
            var data = Sector(track, sector);
            if (data.IsEmpty) break;
            _map[track][sector] = new SectorInfo(SectorState.System, Note: "katalog");
            for (var slot = 0; slot < 8; slot++)
            {
                var entry = data.Slice(slot * 32, 32);
                var typeByte = entry[2];
                if (typeByte == 0) continue; // skasowany albo pusty
                var type = typeByte & 0x0F;
                var name = entry[5..21].ToArray();
                var blocks = entry[30] | (entry[31] << 8);
                var index = _entries.Count;
                var chain = type == 0 ? [] : Chain(entry[3], entry[4], index); // wpisy DEL (separatory) nie zajmuja sektorow
                _raw.Add((name, typeByte, entry[3], entry[4], blocks));
                _chains.Add(chain);
                var typeName = type switch { 1 => "SEQ", 2 => "PRG", 3 => "USR", 4 => "REL", _ => "DEL" };
                var detail = $"{blocks} bloków" + ((typeByte & 0x80) == 0 ? ", niezamknięty (*)" : string.Empty) + ((typeByte & 0x40) != 0 ? ", zablokowany (<)" : string.Empty);
                _entries.Add(new MediaEntry(index, Petscii.Name(name), typeName, chain.Count == 0 ? 0 : ((chain.Count - 1) * 254L) + Math.Max(Sector(chain[^1].Item2, chain[^1].Item3)[1] - 1, 0), $"{detail}; start {entry[3]}/{entry[4]}"));
            }

            (track, sector) = (data[0], data[1]);
        }

        _properties.Add(new("Plików", _entries.Count.ToString(global::System.Globalization.CultureInfo.InvariantCulture)));
    }

    private List<(int, int, int)> Chain(int track, int sector, int entryIndex)
    {
        var chain = new List<(int, int, int)>();
        var visited = new HashSet<(int, int)>();
        while (track != 0 && visited.Add((track, sector)) && chain.Count < 800)
        {
            var data = Sector(track, sector);
            if (data.IsEmpty) break;
            chain.Add((0, track, sector));
            if (_map[track][sector].State != SectorState.System) _map[track][sector] = new SectorInfo(SectorState.Used, entryIndex);
            (track, sector) = (data[0], data[1]);
        }

        return chain;
    }

    private void ApplyErrors()
    {
        if (!_hasErrors) return;
        var offset = _trackOffset[_tracks + 1];
        for (var track = 1; track <= _tracks; track++)
        {
            for (var sector = 0; sector < SectorsIn(track); sector++, offset++)
            {
                if (_data[offset] != 1 && _data[offset] != 0) _map[track][sector] = new SectorInfo(SectorState.Bad, _map[track][sector].EntryIndex, $"błąd {_data[offset]}");
            }
        }
    }

    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry)
    {
        if (entry.Index >= _chains.Count) return default;
        var result = new List<byte>();
        foreach (var (_, track, sector) in _chains[entry.Index])
        {
            var data = Sector(track, sector);
            var last = data[0] == 0;
            result.AddRange(data.Slice(2, last ? Math.Max(data[1] - 1, 0) : 254).ToArray());
        }

        return result.ToArray();
    }

    public MediaPreview Preview(MediaEntry entry)
    {
        var bytes = ReadEntry(entry);
        var span = bytes.Span;
        var title = $"{entry.Name} ({entry.Type}, {span.Length} B)";
        switch (entry.Type)
        {
            case "PRG" when span.Length >= 2:
            {
                var address = span[0] | (span[1] << 8);
                var program = span[2..];
                if (BasicDetokenizer.LooksLikeBasic(program, address))
                    return new MediaPreview(title, BasicDetokenizer.Listing(program), $"Listing BASIC (adres ładowania ${address:X4})", bytes);
                return new MediaPreview(title, $"Program w kodzie maszynowym lub dane.\nAdres ładowania: ${address:X4}\nDługość: {program.Length} B (do ${address + program.Length - 1:X4})", "Opis", bytes);
            }
            case "SEQ":
                return new MediaPreview(title, Petscii.Text(span), "Tekst (PETSCII)", bytes);
            default:
                return new MediaPreview(title, string.Empty, string.Empty, bytes);
        }
    }
}
