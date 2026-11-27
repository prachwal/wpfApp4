using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>T64 tape archive directory and PRG payload reader.</summary>
public sealed class T64MediaFormat : IMediaFormat
{
    private static ReadOnlySpan<byte> Signature => "C64 tape image file"u8;
    public string Id => "t64";
    public string Name => "T64 (tape archive)";
    public string System => "Commodore 64/128/VIC-20";
    public MediaKind Kind => MediaKind.Tape;
    public IReadOnlyList<string> Extensions { get; } = [".t64"];
    public int Probe(string fileName, ReadOnlySpan<byte> data) => data.Length >= 64 && data[..Signature.Length].SequenceEqual(Signature) ? 100 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        if (Probe(fileName, data) == 0) throw new InvalidDataException("Nieprawidłowy nagłówek T64.");
        var slots = BitConverter.ToUInt16(data, 34);
        var used = BitConverter.ToUInt16(data, 36);
        if (used > slots || 64L + slots * 32 > data.Length) throw new InvalidDataException("Nieprawidłowy katalog T64.");
        var title = Petscii.Name(data.AsSpan(40, 24)).TrimEnd('·', ' ');
        var entries = new List<(MediaEntry Entry, byte[] Bytes)>();
        for (var i = 0; i < slots; i++)
        {
            var item = data.AsSpan(64 + i * 32, 32);
            if (item[0] == 0) continue;
            var offset = BitConverter.ToUInt32(item[8..12]);
            if (offset == 0) continue;
            var start = BitConverter.ToUInt16(item[2..4]);
            var end = BitConverter.ToUInt16(item[4..6]);
            var length = end >= start ? end - start : 0;
            if ((ulong)offset + (uint)length > (ulong)data.Length) throw new InvalidDataException("Dane pliku T64 wychodzą poza obraz.");
            var name = Petscii.Name(item[16..32]).TrimEnd('·', ' ');
            var fileType = (item[1] & 0x07) switch { 1 => "SEQ", 2 => "PRG", 3 => "USR", 4 => "REL", _ => "?" };
            var bytes = data.AsSpan((int)offset, length).ToArray();
            if (fileType == "PRG")
            {
                var program = new byte[bytes.Length + 2];
                BitConverter.TryWriteBytes(program, start);
                bytes.CopyTo(program, 2);
                bytes = program;
            }
            entries.Add((new MediaEntry(entries.Count, name, fileType, bytes.Length, $"${start:X4}–${end:X4}"), bytes));
        }
        return new T64Image(string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName) : title, entries);
    }

    private sealed class T64Image(string title, List<(MediaEntry Entry, byte[] Bytes)> files) : IMediaImage
    {
        public string FormatName => "T64";
        public string System => "Commodore 64/128/VIC-20";
        public string Title => title;
        public MediaKind Kind => MediaKind.Tape;
        public IReadOnlyList<KeyValuePair<string, string>> Properties { get; } = [new("Plików", files.Count.ToString(global::System.Globalization.CultureInfo.InvariantCulture))];
        public IReadOnlyList<MediaEntry> Entries { get; } = files.Select(static f => f.Entry).ToArray();
        public DiskGeometryInfo? Geometry => null;
        public IReadOnlyList<TapeSegment> Segments { get; } = [];
        public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
        public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
        public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => default;
        public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => (uint)entry.Index < (uint)files.Count ? files[entry.Index].Bytes : default;
        public MediaPreview Preview(MediaEntry entry) => new($"{entry.Name} ({entry.Type}, {entry.Size} B)", string.Empty, string.Empty, ReadEntry(entry));
    }
}
