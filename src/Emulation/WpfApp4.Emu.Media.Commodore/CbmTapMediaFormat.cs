using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>Obrazy taśm VICE TAP (C64-TAPE-RAW / C16-TAPE-RAW): oś czasu z leaderami, danymi i ciszą oraz statystyki impulsów.</summary>
public sealed class CbmTapMediaFormat : IMediaFormat
{
    public string Id => "cbm-tap";
    public string Name => "TAP (datasette)";
    public string System => "Commodore 64/VIC-20/C16/Plus/4";
    public MediaKind Kind => MediaKind.Tape;
    public IReadOnlyList<string> Extensions { get; } = [".tap"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        data.Length >= 20 && (data[..12].SequenceEqual("C64-TAPE-RAW"u8) || data[..12].SequenceEqual("C16-TAPE-RAW"u8)) ? 95 : 0;

    public IMediaImage Open(string fileName, byte[] data) => new CbmTapMedia(fileName, data);
}

public sealed class CbmTapMedia : IMediaImage
{
    private static readonly string[] Platforms = ["C64", "VIC-20", "C16/Plus/4", "PET", "C5x0", "C6x0/C7x0"];
    private static readonly int[] Clocks = [985_248, 1_108_405, 886_724, 1_000_000, 985_248, 1_000_000];
    private readonly List<(int Start, int Count, double Seconds, string Kind)> _segments = [];
    private readonly List<MediaEntry> _entries = [];
    private readonly List<TapeSegment> _timeline = [];
    private readonly List<byte[]> _raw = [];
    private readonly List<string> _summaries = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];

    public CbmTapMedia(string fileName, byte[] data)
    {
        if (data.Length < 20) throw new InvalidDataException("Plik TAP jest za krótki.");
        var version = data[12];
        var platform = version >= 2 ? Math.Min((int)data[13], Platforms.Length - 1) : 0;
        var clock = Clocks[platform];
        var size = Math.Min(BitConverter.ToInt32(data, 16), data.Length - 20);
        Title = Path.GetFileNameWithoutExtension(fileName);

        // impulsy w cyklach procesora wraz z zakresem bajtów w pliku
        var pulses = new List<(double Cycles, int Offset, int Length)>(size);
        for (var index = 20; index < 20 + size; index++)
        {
            if (data[index] != 0) pulses.Add((data[index] * 8.0, index, 1));
            else if (version >= 1 && index + 3 < data.Length) { pulses.Add((data[index + 1] | (data[index + 2] << 8) | (data[index + 3] << 16), index, 4)); index += 3; }
            else pulses.Add((256 * 8.0, index, 1));
        }

        var total = pulses.Sum(static p => p.Cycles) / clock;
        Segment(pulses, data, clock);
        var (min, max, mean) = pulses.Count == 0 ? (0, 0, 0) : (pulses.Min(static p => p.Cycles), pulses.Max(static p => p.Cycles), pulses.Average(static p => p.Cycles));
        _properties.Add(new("Wersja TAP", version.ToString(CultureInfo.InvariantCulture)));
        _properties.Add(new("Platforma", Platforms[platform]));
        _properties.Add(new("Impulsy", pulses.Count.ToString(CultureInfo.InvariantCulture)));
        _properties.Add(new("Czas", TimeSpan.FromSeconds(total).ToString(@"m\:ss\.f", CultureInfo.InvariantCulture)));
        _properties.Add(new("Impuls (min / średni / maks)", $"{min / clock * 1e6:F0} / {mean / clock * 1e6:F0} / {max / clock * 1e6:F0} µs"));
        _properties.Add(new("Odcinki", _entries.Count.ToString(CultureInfo.InvariantCulture)));
        Properties = _properties;
    }

    public string FormatName => "TAP";
    public string System => "Commodore (datasette)";
    public string Title { get; }
    public MediaKind Kind => MediaKind.Tape;
    public IReadOnlyList<KeyValuePair<string, string>> Properties { get; }
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry => null;
    public IReadOnlyList<TapeSegment> Segments => _timeline;

    public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => default;
    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => entry.Index < _raw.Count ? _raw[entry.Index] : default;

    public MediaPreview Preview(MediaEntry entry) =>
        new($"{entry.Name} ({entry.Type})", entry.Index < _summaries.Count ? _summaries[entry.Index] : string.Empty, "Statystyka impulsów", ReadEntry(entry));

    // Odcinek "leader": ponad 100 kolejnych par impulsow (pelny okres) o podobnej dlugosci (+-15% wzgledem pierwszej pary); "cisza": impuls dluzszy niz 50 ms; reszta to dane.
    private static int LeaderRun(List<(double Cycles, int Offset, int Length)> pulses, int start, int clock)
    {
        if (start + 1 >= pulses.Count) return 0;
        var reference = pulses[start].Cycles + pulses[start + 1].Cycles;
        var position = start;
        while (position + 1 < pulses.Count && pulses[position].Cycles / clock <= 0.05 && pulses[position + 1].Cycles / clock <= 0.05
               && Math.Abs(pulses[position].Cycles + pulses[position + 1].Cycles - reference) <= reference * 0.15) position += 2;
        return position - start;
    }

    private void Segment(List<(double Cycles, int Offset, int Length)> pulses, byte[] file, int clock)
    {
        var index = 0;
        var elapsed = 0.0;
        while (index < pulses.Count)
        {
            var start = index;
            string kind;
            if (pulses[index].Cycles / clock > 0.05)
            {
                kind = "cisza";
                index++;
            }
            else if (LeaderRun(pulses, index, clock) >= 200)
            {
                kind = "leader";
                index += LeaderRun(pulses, index, clock);
            }
            else
            {
                kind = "dane";
                index++;
                while (index < pulses.Count && pulses[index].Cycles / clock <= 0.05 && LeaderRun(pulses, index, clock) < 200) index++;
            }

            var slice = pulses.GetRange(start, index - start);
            var seconds = slice.Sum(static p => p.Cycles) / clock;
            var avgUs = slice.Average(static p => p.Cycles) / clock * 1e6;
            var number = _entries.Count;
            var raw = new List<byte>();
            foreach (var pulse in slice) raw.AddRange(file.AsSpan(pulse.Offset, pulse.Length).ToArray());
            _raw.Add([.. raw]);
            _timeline.Add(new TapeSegment(TimeSpan.FromSeconds(elapsed), TimeSpan.FromSeconds(seconds), kind, $"{slice.Count} impulsów"));
            var summary = new StringBuilder();
            summary.AppendLine(CultureInfo.InvariantCulture, $"Odcinek {number + 1}: {kind}");
            summary.AppendLine(CultureInfo.InvariantCulture, $"Początek: {TimeSpan.FromSeconds(elapsed):m\\:ss\\.ff}, długość: {seconds:F2} s");
            summary.AppendLine(CultureInfo.InvariantCulture, $"Impulsów: {slice.Count}, średnio {avgUs:F0} µs ({1e6 / avgUs:F0} Hz)");
            if (kind == "leader") summary.AppendLine("Ton wiodący przed blokiem danych (synchronizacja odtwarzacza).");
            _summaries.Add(summary.ToString());
            _segments.Add((start, slice.Count, seconds, kind));
            _entries.Add(new MediaEntry(number, $"{kind} {number + 1}", kind, _raw[number].Length, $"{TimeSpan.FromSeconds(elapsed):m\\:ss\\.f}, {seconds:F1} s, {slice.Count} impulsów"));
            elapsed += seconds;
        }
    }
}
