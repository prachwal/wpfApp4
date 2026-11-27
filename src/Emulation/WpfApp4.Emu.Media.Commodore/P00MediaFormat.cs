using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>PC64 P00/S00/U00: 26-byte header followed by one file payload.</summary>
public sealed class P00MediaFormat : IMediaFormat
{
    private static ReadOnlySpan<byte> Signature => "C64File\0"u8;
    public string Id => "p00";
    public string Name => "P00 (PC64 single file)";
    public string System => "Commodore 64/128/VIC-20";
    public MediaKind Kind => MediaKind.Tape;
    public IReadOnlyList<string> Extensions { get; } = [".p00", ".s00", ".u00"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        data.Length >= 26 && data[..8].SequenceEqual(Signature) ? 100 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        if (Probe(fileName, data) == 0) throw new InvalidDataException("Nieprawidłowy nagłówek P00.");
        var name = Petscii.Name(data.AsSpan(8, 17)).TrimEnd('·', ' ');
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(fileName);
        var type = Path.GetExtension(fileName).ToLowerInvariant() switch { ".s00" => "SEQ", ".u00" => "USR", _ => "PRG" };
        return new P00Image(name, type, data.AsSpan(26).ToArray());
    }

    private sealed class P00Image(string name, string type, byte[] payload) : IMediaImage
    {
        public string FormatName => "P00";
        public string System => "Commodore 64/128/VIC-20";
        public string Title => name;
        public MediaKind Kind => MediaKind.Tape;
        public IReadOnlyList<KeyValuePair<string, string>> Properties { get; } = [new("Nazwa pliku", name), new("Bajty danych", payload.Length.ToString(global::System.Globalization.CultureInfo.InvariantCulture))];
        public IReadOnlyList<MediaEntry> Entries { get; } = [new MediaEntry(0, name, type, payload.Length, "PC64 single-file container")];
        public DiskGeometryInfo? Geometry => null;
        public IReadOnlyList<TapeSegment> Segments { get; } = [];
        public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
        public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
        public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => default;
        public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => entry.Index == 0 ? payload : default;
        public MediaPreview Preview(MediaEntry entry) => new($"{name} ({type}, {payload.Length} B)", string.Empty, string.Empty, ReadEntry(entry));
    }
}
