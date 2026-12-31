using System.Globalization;
using System.Text;

namespace WpfApp4.Emu.Abstractions.Media;

/// <summary>
/// Generic read-only <see cref="IMediaImage"/> backed by sector reads. Provides full sector-map geometry,
/// per-track browsing, printable ASCII preview and raw hex inspection for any disk image format,
/// even before a dedicated filesystem parser is added.
/// </summary>
public sealed class RawDiskMediaImage : IMediaImage
{
    private readonly Func<int, int, int, ReadOnlyMemory<byte>> _readSector;
    private readonly Func<int, int, int, SectorInfo>? _sectorInfo;
    private readonly List<MediaEntry> _entries = [];
    private readonly List<List<(int Side, int Track, int Sector)>> _entrySectors = [];

    public RawDiskMediaImage(
        string formatName,
        string system,
        string title,
        IReadOnlyList<KeyValuePair<string, string>> properties,
        DiskGeometryInfo geometry,
        Func<int, int, int, ReadOnlyMemory<byte>> readSector,
        Func<int, int, int, SectorInfo>? sectorInfo = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formatName);
        ArgumentException.ThrowIfNullOrWhiteSpace(system);
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(readSector);

        FormatName = formatName;
        System = system;
        Title = title ?? string.Empty;
        Properties = properties;
        Geometry = geometry;
        _readSector = readSector;
        _sectorInfo = sectorInfo;

        int index = 0;
        for (int track = geometry.FirstTrack; track < geometry.FirstTrack + geometry.Tracks; track++)
        {
            for (int side = 0; side < geometry.Sides; side++)
            {
                int sectorCount = geometry.SectorsOnTrack(side, track);
                List<(int Side, int Track, int Sector)> sectors = new(sectorCount);
                long size = 0;
                for (int sector = geometry.FirstSector; sector < geometry.FirstSector + sectorCount; sector++)
                {
                    sectors.Add((side, track, sector));
                    size += _readSector(side, track, sector).Length;
                }

                string label = geometry.Sides > 1
                    ? string.Create(CultureInfo.InvariantCulture, $"Track {track:D2} / Side {side}")
                    : string.Create(CultureInfo.InvariantCulture, $"Track {track:D2}");
                string detail = string.Create(CultureInfo.InvariantCulture, $"{sectorCount} × {geometry.SectorSize} B");
                _entries.Add(new MediaEntry(index++, label, "TRK", size, detail));
                _entrySectors.Add(sectors);
            }
        }
    }

    public string FormatName { get; }
    public string System { get; }
    public string Title { get; }
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties { get; }
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry { get; }
    public IReadOnlyList<TapeSegment> Segments => [];

    public SectorInfo GetSector(int side, int track, int sector)
    {
        if (_sectorInfo is not null)
        {
            return _sectorInfo(side, track, sector);
        }

        ReadOnlyMemory<byte> data = _readSector(side, track, sector);
        return data.IsEmpty ? new SectorInfo(SectorState.Unknown) : new SectorInfo(SectorState.Used);
    }

    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => _readSector(side, track, sector);

    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) =>
        (uint)entry.Index < (uint)_entrySectors.Count ? _entrySectors[entry.Index] : [];

    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry)
    {
        if ((uint)entry.Index >= (uint)_entrySectors.Count)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        List<(int Side, int Track, int Sector)> sectors = _entrySectors[entry.Index];
        using MemoryStream ms = new(sectors.Count * (Geometry?.SectorSize ?? 512));
        foreach ((int side, int track, int sector) in sectors)
        {
            ReadOnlyMemory<byte> data = _readSector(side, track, sector);
            if (!data.IsEmpty)
            {
                ms.Write(data.Span);
            }
        }

        return ms.ToArray();
    }

    public MediaPreview Preview(MediaEntry entry)
    {
        ReadOnlyMemory<byte> raw = ReadEntry(entry);
        return new MediaPreview(entry.Name, ExtractPrintableAscii(raw.Span, maxBytes: 4096), "Raw Track ASCII", raw);
    }

    private static string ExtractPrintableAscii(ReadOnlySpan<byte> data, int maxBytes)
    {
        int len = Math.Min(data.Length, maxBytes);
        StringBuilder sb = new(len);
        for (int i = 0; i < len; i++)
        {
            byte b = data[i];
            sb.Append(b is >= 0x20 and <= 0x7E ? (char)b : b is 0x0A or 0x0D ? '\n' : '.');
        }
        return sb.ToString();
    }
}
