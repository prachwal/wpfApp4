using System.Globalization;
using System.IO;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Apple2;

/// <summary>Apple DOS 3.3 140 KiB floppy format (.dsk, .do).</summary>
public sealed class Dos33MediaFormat : IMediaFormat
{
    public const int TrackCount = 35;
    public const int SectorsPerTrack = 16;
    public const int SectorSize = 256;
    public const int ImageSize = TrackCount * SectorsPerTrack * SectorSize;

    public string Id => "dos33";
    public string Name => "Apple DOS 3.3";
    public string System => "Apple II / IIe";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".dsk", ".do"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        string ext = Path.GetExtension(fileName);
        if (!ext.Equals(".dsk", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".do", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (data.Length != ImageSize) return 0;
        int vtoc = 17 * SectorsPerTrack * SectorSize;
        if (data[vtoc + 0x34] == TrackCount && data[vtoc + 0x35] == SectorsPerTrack && data[vtoc + 0x37] == 1)
            return 90;
        return 45;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length != ImageSize) throw new InvalidDataException("Obraz DOS 3.3 musi mieć dokładnie 143 360 bajtów.");
        return new Dos33MediaImage(data.ToArray());
    }

    private sealed class Dos33MediaImage : IMediaImage
    {
        private readonly byte[] _data;
        private readonly List<(MediaEntry Entry, List<(int Track, int Sector)> Sectors)> _files = [];
        private readonly List<MediaEntry> _entries = [];
        private readonly int _volume;

        public Dos33MediaImage(byte[] data)
        {
            _data = data;
            Geometry = new DiskGeometryInfo(TrackCount, 1, SectorSize, (_, _) => SectorsPerTrack);
            int vtoc = 17 * SectorsPerTrack * SectorSize;
            _volume = data[vtoc + 0x06];
            ParseCatalog(data[vtoc + 1], data[vtoc + 2]);
        }

        public string FormatName => "DOS 3.3";
        public string System => "Apple II / IIe";
        public string Title => $"VOL {_volume}";
        public MediaKind Kind => MediaKind.Disk;
        public DiskGeometryInfo? Geometry { get; }
        public IReadOnlyList<TapeSegment> Segments => [];
        public IReadOnlyList<MediaEntry> Entries => _entries;
        public IReadOnlyList<KeyValuePair<string, string>> Properties =>
            [new("Wolumin", _volume.ToString(CultureInfo.InvariantCulture)), new("Pliki", _entries.Count.ToString(CultureInfo.InvariantCulture))];

        public SectorInfo GetSector(int side, int track, int sector)
        {
            if (track < 0 || track >= TrackCount || sector < 0 || sector >= SectorsPerTrack) return new(SectorState.Unknown);
            if (track < 3 || track == 17) return new(SectorState.System);
            foreach (var f in _files)
                if (f.Sectors.Contains((track, sector))) return new(SectorState.Used, f.Entry.Index);
            return new(SectorState.Free);
        }

        public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) =>
            _files.FirstOrDefault(f => f.Entry.Index == entry.Index) is { Sectors: not null } found
                ? [.. found.Sectors.Select(s => (0, s.Track, s.Sector))]
                : [];

        public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) =>
            track >= 0 && track < TrackCount && sector >= 0 && sector < SectorsPerTrack
                ? _data.AsMemory((track * SectorsPerTrack + sector) * SectorSize, SectorSize)
                : ReadOnlyMemory<byte>.Empty;

        public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry)
        {
            if (_files.FirstOrDefault(f => f.Entry.Index == entry.Index) is not { Sectors: not null } found)
                return ReadOnlyMemory<byte>.Empty;
            byte[] buf = new byte[found.Sectors.Count * SectorSize];
            for (int i = 0; i < found.Sectors.Count; i++)
                ReadSector(0, found.Sectors[i].Track, found.Sectors[i].Sector).Span.CopyTo(buf.AsSpan(i * SectorSize));
            return buf;
        }

        public MediaPreview Preview(MediaEntry entry)
        {
            byte[] raw = ReadEntry(entry).ToArray();
            string text = entry.Type == "T"
                ? DecodeAppleText(raw)
                : string.Empty;
            return new MediaPreview(entry.Name, text, entry.Type == "T" ? "Tekst ASCII" : "Dane binarne", raw);
        }

        private static string DecodeAppleText(byte[] raw)
        {
            var sb = new StringBuilder();
            foreach (byte b in raw)
            {
                if (b == 0) break;
                char ch = (char)(b & 0x7F);
                sb.Append(ch == '\r' ? '\n' : ch);
            }
            return sb.ToString();
        }

        private void ParseCatalog(int track, int sector)
        {
            int safety = 0;
            int index = 0;
            while (track > 0 && track < TrackCount && sector >= 0 && sector < SectorsPerTrack && safety++ < 32)
            {
                int off = (track * SectorsPerTrack + sector) * SectorSize;
                for (int slot = 0; slot < 7; slot++)
                {
                    int e = off + 0x0B + slot * 35;
                    byte tsTrack = _data[e];
                    if (tsTrack == 0 || tsTrack == 0xFF) continue;
                    byte tsSector = _data[e + 1];
                    byte ft = (byte)(_data[e + 2] & 0x7F);
                    var sb = new StringBuilder(30);
                    for (int i = 0; i < 30; i++)
                    {
                        char ch = (char)(_data[e + 3 + i] & 0x7F);
                        if (ch != 0) sb.Append(ch);
                    }
                    string name = sb.ToString().TrimEnd();
                    int sectorCount = _data[e + 33] | (_data[e + 34] << 8);
                    var sectors = ReadTsChain(tsTrack, tsSector);
                    string type = ft switch { 0x00 => "T", 0x01 => "I", 0x02 => "A", 0x04 => "B", 0x08 => "S", 0x10 => "R", _ => "?" };
                    var entry = new MediaEntry(index++, name, type, sectors.Count * SectorSize, $"{sectorCount} sec");
                    _files.Add((entry, sectors));
                    _entries.Add(entry);
                }
                track = _data[off + 1];
                sector = _data[off + 2];
            }
        }

        private List<(int Track, int Sector)> ReadTsChain(int track, int sector)
        {
            var list = new List<(int Track, int Sector)>();
            int safety = 0;
            while (track > 0 && track < TrackCount && sector >= 0 && sector < SectorsPerTrack && safety++ < 32)
            {
                int off = (track * SectorsPerTrack + sector) * SectorSize;
                for (int i = 0; i < 122; i++)
                {
                    int dt = _data[off + 12 + i * 2];
                    int ds = _data[off + 13 + i * 2];
                    if (dt > 0 && dt < TrackCount && ds >= 0 && ds < SectorsPerTrack) list.Add((dt, ds));
                }
                track = _data[off + 1];
                sector = _data[off + 2];
            }
            return list;
        }
    }
}
