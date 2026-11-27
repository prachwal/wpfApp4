using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Media.Amstrad;

/// <summary>Obrazy dyskietek CPC (DSK „MV - CPC” i „EXTENDED CPC DSK”) z katalogiem AMSDOS.</summary>
public sealed class CpcDskMediaFormat : IMediaFormat
{
    public string Id => "cpc-dsk";
    public string Name => "DSK (AMSDOS)";
    public string System => "Amstrad CPC";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".dsk"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) => DskImage.IsDsk(data) ? 98 : 0;

    public IMediaImage Open(string fileName, byte[] data) => new CpcDskMedia(fileName, data);
}

/// <summary>
/// Obraz DSK otwarty do przeglądania. Katalog AMSDOS: układ DATA (ID C1–C9, katalog na ścieżce 0) albo SYSTEM (ID 41–49,
/// ścieżki 0–1 systemowe, katalog na ścieżce 2), wg ID pierwszego sektora ścieżki 0. Blok AMSDOS = 1 KB = dwa sektory 512 B;
/// sektory szukane po ID (R), bo na dysku są przeplatane (41, 46, 42, 47…).
/// </summary>
public sealed class CpcDskMedia : IMediaImage
{
    private const int SectorsPerTrack = 9, SectorSize = 512, BlockSize = 1024, DirectoryBlocks = 2, DirectoryEntrySize = 32;
    private readonly DskImage _image;
    private readonly int _firstTrack;     // 0 (DATA), 2 (SYSTEM), -1 gdy nieznany układ
    private readonly byte _firstId;       // 0xC1 (DATA), 0x41 (SYSTEM)
    private readonly SectorInfo[][][] _map; // [strona][ścieżka][sektor w kolejności na ścieżce]
    private readonly List<MediaEntry> _entries = [];
    private readonly List<byte[]> _content = [];
    private readonly List<IReadOnlyList<(int Side, int Track, int Sector)>> _sectorsOf = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];

    public CpcDskMedia(string fileName, byte[] data)
    {
        _image = DskImage.Load(data, writable: false);
        Title = Path.GetFileNameWithoutExtension(fileName);
        var track0 = _image.Track(0, 0)?.Sectors.Select(static s => s.R).DefaultIfEmpty((byte)0).Min() ?? 0;
        (_firstTrack, _firstId) = track0 switch { 0xC1 => (0, (byte)0xC1), 0x41 => (2, (byte)0x41), _ => (-1, (byte)0) };

        _map = new SectorInfo[_image.HeadCount][][];
        for (var side = 0; side < _image.HeadCount; side++)
        {
            _map[side] = new SectorInfo[_image.TrackCount][];
            for (var track = 0; track < _image.TrackCount; track++)
                _map[side][track] = Enumerable.Repeat(new SectorInfo(SectorState.Free), _image.Track(track, side)?.Sectors.Count ?? 0).ToArray();
        }

        if (_firstTrack == 2) for (var track = 0; track < 2; track++) MarkTrack(track, new SectorInfo(SectorState.System, Note: "ścieżka systemowa (CP/M)"));
        if (_firstTrack >= 0) ReadDirectory();
        // Bloki AMSDOS liczymy tylko z formatowanych ścieżek (np. 40 z 43 w extended).
        var blocks = _firstTrack < 0 ? 0 : Enumerable.Range(_firstTrack, _image.TrackCount - _firstTrack).Count(t => _image.Track(t, 0) is not null) * SectorsPerTrack / 2;

        Geometry = new DiskGeometryInfo(_image.TrackCount, _image.HeadCount, SectorSize, (side, track) => _image.Track(track, side)?.Sectors.Count ?? 0);
        for (var side = 0; side < _image.HeadCount; side++)
            for (var track = 0; track < _image.TrackCount; track++)
                for (var sector = 0; sector < _map[side][track].Length; sector++)
                {
                    var status = _image.Track(track, side)!.Sectors[sector];
                    if ((status.Status1 | status.Status2) != 0) _map[side][track][sector] = new SectorInfo(SectorState.Bad, _map[side][track][sector].EntryIndex, $"ST1={status.Status1:X2} ST2={status.Status2:X2}");
                }

        _properties.Add(new("Format", _image.Extended ? "EXTENDED CPC DSK" : "MV - CPC (standard)"));
        _properties.Add(new("Geometria", $"{_image.TrackCount} ścieżek × {_image.HeadCount} str. × {SectorsPerTrack} sektorów × {SectorSize} B"));
        _properties.Add(new("Układ AMSDOS", _firstTrack switch { 0 => "DATA", 2 => "SYSTEM", _ => "nieznany (katalog niedostępny)" }));
        _properties.Add(new("Pliki", _entries.Count.ToString(CultureInfo.InvariantCulture)));
        if (_firstTrack >= 0) _properties.Add(new("Wolne", $"{Math.Max(0, blocks - DirectoryBlocks - UsedBlocks)} KB (z {blocks} KB)"));
    }

    public string FormatName => "DSK";
    public string System => "Amstrad CPC";
    public string Title { get; }
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties => _properties;
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry { get; }
    public IReadOnlyList<TapeSegment> Segments { get; } = [];

    private int UsedBlocks => _sectorsOf.Sum(static s => s.Count) / 2;

    public SectorInfo GetSector(int side, int track, int sector) =>
        side >= 0 && side < _map.Length && track >= 0 && track < _map[side].Length && sector >= 0 && sector < _map[side][track].Length
            ? _map[side][track][sector] : new SectorInfo(SectorState.Unknown);

    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) =>
        side >= 0 && side < _image.HeadCount && _image.Track(track, side) is { } t && sector >= 0 && sector < t.Sectors.Count ? t.Sectors[sector].Data : default;

    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => entry.Index < _sectorsOf.Count ? _sectorsOf[entry.Index] : [];

    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => entry.Index < _content.Count ? _content[entry.Index] : default;

    public MediaPreview Preview(MediaEntry entry)
    {
        var raw = ReadEntry(entry);
        var body = raw.Span;
        if (body.Length >= 128 && ValidHeader(body)) body = body[128..];
        var printable = body.Length > 0 && body.IndexOfAnyExcept(Printable) < 0;
        var text = printable ? Encoding.Latin1.GetString(body) : string.Empty;
        return new MediaPreview($"{entry.Name} ({entry.Type})", text, printable ? "Tekst" : string.Empty, raw);
    }

    private static readonly byte[] Printable = [0x09, 0x0A, 0x0D, .. Enumerable.Range(0x20, 0x5F).Select(static i => (byte)i), 0x1A];

    private void MarkTrack(int track, SectorInfo info)
    {
        for (var side = 0; side < _image.HeadCount; side++)
            for (var sector = 0; sector < _map[side][track].Length; sector++) _map[side][track][sector] = info;
    }

    /// <summary>Sektory bloku AMSDOS: 2·blok + k w liniowej numeracji od pierwszej ścieżki katalogu; ID = pierwsze ID + s % 9.</summary>
    private (int Track, int Sector)? Locate(int block, int half)
    {
        var s = (2 * block) + half;
        var track = _firstTrack + (s / SectorsPerTrack);
        var id = _firstId + (s % SectorsPerTrack);
        var index = _image.Track(track, 0)?.Sectors.FindIndex(x => x.R == id) ?? -1;
        return index < 0 ? null : (track, index);
    }

    private byte[] ReadBlock(int block)
    {
        var result = new byte[BlockSize];
        for (var half = 0; half < 2; half++)
            if (Locate(block, half) is { } at)
            {
                var data = _image.Track(at.Track, 0)!.Sectors[at.Sector].Data;
                data.AsSpan(0, Math.Min(data.Length, SectorSize)).CopyTo(result.AsSpan(half * SectorSize));
            }

        return result;
    }

    private void ReadDirectory()
    {
        var directory = new byte[DirectoryBlocks * BlockSize];
        for (var block = 0; block < DirectoryBlocks; block++)
        {
            ReadBlock(block).CopyTo(directory, block * BlockSize);
            for (var half = 0; half < 2; half++)
                if (Locate(block, half) is { } at) _map[0][at.Track][at.Sector] = new SectorInfo(SectorState.System, Note: "katalog");
        }

        var files = new Dictionary<(int User, string Name, string Ext), List<(int Ex, int Records, List<int> Blocks, bool ReadOnly, bool System)>>();
        for (var at = 0; at < directory.Length; at += DirectoryEntrySize)
        {
            var user = (int)directory[at];
            if (user > 15) continue; // 0xE5 = skasowany wpis
            var name = Encoding.Latin1.GetString(directory, at + 1, 8).TrimEnd();
            // bit 7 bajtów rozszerzenia to atrybuty (R/O, SYS), nie część nazwy
            var ext = new string(Encoding.Latin1.GetString(directory, at + 9, 3).Select(static c => (char)(c & 0x7F)).ToArray()).TrimEnd();
            var extent = (directory[at + 12] & 0x1F) | ((directory[at + 14] & 0x3F) << 5);
            var blocks = new List<int>();
            for (var i = 16; i < DirectoryEntrySize; i++) if (directory[at + i] != 0) blocks.Add(directory[at + i]);
            var key = (user, name, ext);
            if (!files.TryGetValue(key, out var list)) files[key] = list = [];
            list.Add((extent, directory[at + 15], blocks, (directory[at + 9] & 0x80) != 0, (directory[at + 10] & 0x80) != 0));
        }

        foreach (var ((user, name, ext), extents) in files)
        {
            var index = _entries.Count;
            var ordered = extents.OrderBy(static e => e.Ex).ToList();
            var content = new List<byte>();
            var sectors = new List<(int Side, int Track, int Sector)>();
            foreach (var extent in ordered)
            {
                var chunk = new List<byte>();
                foreach (var block in extent.Blocks)
                {
                    chunk.AddRange(ReadBlock(block));
                    for (var half = 0; half < 2; half++)
                        if (Locate(block, half) is { } at)
                        {
                            sectors.Add((0, at.Track, at.Sector));
                            _map[0][at.Track][at.Sector] = new SectorInfo(SectorState.Used, index);
                        }
                }

                content.AddRange(chunk.Take(extent.Records * 128));
            }

            var bytes = content.ToArray();
            var header = bytes.Length >= 128 && ValidHeader(bytes);
            var type = header ? bytes[18] switch { 0 => "BAS", 1 => "BAS zabezp.", 2 => "BIN", _ => "nagłówek?" } : "bez nagłówka";
            var detail = new List<string>();
            if (header && bytes[18] == 2) detail.Add($"adres &{bytes[21] | (bytes[22] << 8):X4}, start &{bytes[26] | (bytes[27] << 8):X4}, {bytes[24] | (bytes[25] << 8)} B");
            if (ordered[0].ReadOnly) detail.Add("tylko do odczytu");
            if (ordered[0].System) detail.Add("systemowy");
            if (user != 0) detail.Add($"user {user}");
            var display = string.IsNullOrEmpty(ext) ? name : $"{name}.{ext}";
            _entries.Add(new MediaEntry(index, display, type, extents.Sum(static e => (long)e.Records) * 128, string.Join(", ", detail)));
            _content.Add(bytes);
            _sectorsOf.Add(sectors);
        }
    }

    private static bool ValidHeader(ReadOnlySpan<byte> data)
    {
        var sum = 0;
        for (var i = 0; i < 67; i++) sum += data[i];
        return (sum & 0xFFFF) == (data[67] | (data[68] << 8));
    }
}
