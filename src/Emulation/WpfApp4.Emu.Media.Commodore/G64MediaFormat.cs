using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>G64 raw GCR track table and byte-stream browser (no sector decoding).</summary>
public sealed class G64MediaFormat : IMediaFormat
{
    private static ReadOnlySpan<byte> Signature => "GCR-1541"u8;
    public string Id => "g64";
    public string Name => "G64 (1541 GCR tracks)";
    public string System => "Commodore 64/128/1571";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".g64"];
    public int Probe(string fileName, ReadOnlySpan<byte> data) => data.Length >= 12 && data[..8].SequenceEqual(Signature) ? 100 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        if (Probe(fileName, data) == 0) throw new InvalidDataException("Nieprawidłowy nagłówek G64.");
        var trackCount = data[9];
        if (trackCount == 0 || 12L + trackCount * 8 > data.Length) throw new InvalidDataException("Nieprawidłowa tabela ścieżek G64.");
        var tracks = new List<(MediaEntry Entry, byte[] Bytes)>();
        for (var i = 0; i < trackCount; i++)
        {
            var offset = BitConverter.ToUInt32(data, 12 + i * 4);
            if (offset == 0) continue;
            if ((ulong)offset + 2 > (ulong)data.Length) throw new InvalidDataException("Nieprawidłowy offset ścieżki G64.");
            var length = BitConverter.ToUInt16(data, (int)offset);
            if (length == 0) continue;
            if ((ulong)offset + 2 + length > (ulong)data.Length) throw new InvalidDataException("Dane ścieżki G64 wychodzą poza obraz.");
            var bytes = data.AsSpan((int)offset + 2, length).ToArray();
            tracks.Add((new MediaEntry(tracks.Count, $"Ścieżka {(i / 2) + 1}, półścieżka {i + 1}", "GCR", bytes.Length, $"{bytes.Length} bajtów surowego strumienia"), bytes));
        }
        return new G64Image(Path.GetFileNameWithoutExtension(fileName), trackCount, tracks);
    }

    private sealed class G64Image(string title, int trackCount, List<(MediaEntry Entry, byte[] Bytes)> tracks) : IMediaImage
    {
        public string FormatName => "G64";
        public string System => "Commodore 64/128/1571";
        public string Title => title;
        public MediaKind Kind => MediaKind.Disk;
        public IReadOnlyList<KeyValuePair<string, string>> Properties { get; } = [new("Półścieżek w tabeli", trackCount.ToString(global::System.Globalization.CultureInfo.InvariantCulture)), new("Półścieżek z danymi", tracks.Count.ToString(global::System.Globalization.CultureInfo.InvariantCulture)), new("Dekodowanie sektorów", "niedostępne w podglądzie")];
        public IReadOnlyList<MediaEntry> Entries { get; } = tracks.Select(static t => t.Entry).ToArray();
        public DiskGeometryInfo? Geometry => null;
        public IReadOnlyList<TapeSegment> Segments { get; } = [];
        public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
        public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
        public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => default;
        public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => (uint)entry.Index < (uint)tracks.Count ? tracks[entry.Index].Bytes : default;
        public MediaPreview Preview(MediaEntry entry) => new($"{entry.Name} (GCR, {entry.Size} B)", "Surowe dane ścieżki GCR; podgląd nie dekoduje sektorów.", "Opis", ReadEntry(entry));
    }
}
