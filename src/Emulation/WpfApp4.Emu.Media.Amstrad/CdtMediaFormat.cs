using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Amstrad;

/// <summary>Obrazy taśm CPC w formacie CDT (TZX „ZXTape!”): bloki z nagłówkami plików CPC (blok 0x11, pierwszy bajt 0x2C) i danymi (0x16).</summary>
public sealed class CdtMediaFormat : IMediaFormat
{
    public string Id => "cpc-cdt";
    public string Name => "CDT (kaseta CPC)";
    public string System => "Amstrad CPC";
    public MediaKind Kind => MediaKind.Tape;
    public IReadOnlyList<string> Extensions { get; } = [".cdt"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) => data.Length >= 10 && data[..7].SequenceEqual("ZXTape!"u8) && data[7] == 0x1A ? 95 : 0;

    public IMediaImage Open(string fileName, byte[] data) => new CdtMedia(fileName, data);
}

/// <summary>Taśma CDT otwarta do przeglądania: lista bloków, nazwy plików z nagłówków CPC i ich typ (BAS/BIN) oraz adresy.</summary>
public sealed class CdtMedia : IMediaImage
{
    private readonly List<MediaEntry> _entries = [];
    private readonly List<byte[]> _content = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];

    public CdtMedia(string fileName, byte[] data)
    {
        if (data.Length < 10 || !data.AsSpan(0, 7).SequenceEqual("ZXTape!"u8) || data[7] != 0x1A) throw new InvalidDataException("To nie jest plik CDT (brak nagłówka „ZXTape!”).");
        Title = Path.GetFileNameWithoutExtension(fileName);
        var blocks = 0;
        string? current = null;
        var position = 10;
        while (position < data.Length)
        {
            var id = data[position++];
            var length = SkipBlock(data, id, ref position);
            if (length < 0) continue; // blok bez danych (pauza, grupa, tekst…)
            blocks++;
            var payload = data.AsSpan(position - length, length).ToArray();
            var body = payload.Length > 1 ? payload[1..] : Array.Empty<byte>(); // bez bajtu synchronizacji (0x2C/0x16)
            var index = _entries.Count;
            if (payload.Length >= 29 && payload[0] == 0x2C)
            {
                current = Encoding.Latin1.GetString(payload, 1, 16).TrimEnd('\0', ' ');
                var type = payload[19] switch { 0 => "BAS", 1 => "BAS zabezp.", 2 => "BIN", _ => $"typ {payload[19]:X2}" };
                var load = payload[22] | (payload[23] << 8);
                var exec = payload[27] | (payload[28] << 8);
                var logical = payload[25] | (payload[26] << 8);
                _entries.Add(new MediaEntry(index, current, "nagłówek " + type, logical, $"adres &{load:X4}, start &{exec:X4}, {logical} B"));
            }
            else
            {
                var name = current is null ? $"blok {index + 1}" : current;
                _entries.Add(new MediaEntry(index, name, "dane", body.Length, $"{body.Length} B w bloku {index + 1}"));
            }

            _content.Add(body);
        }

        _properties.Add(new("Wersja TZX", $"{data[8]}.{data[9]:D2}"));
        _properties.Add(new("Bloki", blocks.ToString(CultureInfo.InvariantCulture)));
        _properties.Add(new("Pliki (nagłówki)", _entries.Count(static e => e.Type.StartsWith("nagłówek", StringComparison.Ordinal)).ToString(CultureInfo.InvariantCulture)));
    }

    public string FormatName => "CDT";
    public string System => "Amstrad CPC (taśma)";
    public string Title { get; }
    public MediaKind Kind => MediaKind.Tape;
    public IReadOnlyList<KeyValuePair<string, string>> Properties => _properties;
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry => null;

    /// <summary>Oś czasu nie jest liczona (wymagałaby sumy pauz i impulsów TZX); lista bloków jest w <see cref="Entries"/>.</summary>
    public IReadOnlyList<TapeSegment> Segments { get; } = [];

    public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => default;
    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => entry.Index < _content.Count ? _content[entry.Index] : default;

    public MediaPreview Preview(MediaEntry entry) =>
        new($"{entry.Name} ({entry.Type})", entry.Detail, "Opis bloku", ReadEntry(entry));

    /// <summary>Przechodzi przez blok o danym ID. Zwraca długość danych bloku (od pierwszego bajtu danych, już za pozycją) albo -1, gdy blok nie ma danych do zapisania.</summary>
    private static int SkipBlock(byte[] data, byte id, ref int position)
    {
        switch (id)
        {
            case 0x10: // standardowy: pauza, długość, dane
            {
                var length = ReadU16(data, position + 2);
                position += 4;
                return Take(data, ref position, length);
            }
            case 0x11: // turbo: 15 bajtów parametrów, potem 3-bajtowa długość danych
            {
                var length = ReadU24(data, position + 15);
                position += 18;
                return Take(data, ref position, length);
            }
            case 0x14: // czyste dane: 7 bajtów parametrów, potem 3-bajtowa długość
            {
                var length = ReadU24(data, position + 7);
                position += 10;
                return Take(data, ref position, length);
            }
            case 0x12: position += 4; return -1;
            case 0x13: position += 1 + (2 * data[position]); return -1;
            case 0x20: position += 2; return -1;
            case 0x21: position += 1 + data[position]; return -1;
            case 0x22: case 0x25: case 0x27: return -1;
            case 0x23: case 0x24: position += 2; return -1;
            case 0x26: position += 2 + (2 * ReadU16(data, position)); return -1;
            case 0x28: position += 2 + ReadU16(data, position); return -1;
            case 0x2A: return -1;
            case 0x30: position += 1 + data[position]; return -1;
            case 0x31: position += 2 + data[position + 1]; return -1;
            case 0x32: position += 2 + ReadU16(data, position); return -1;
            case 0x33: position += 1 + (3 * data[position]); return -1;
            case 0x35: position += 14 + ReadU32(data, position + 10); return -1;
            case 0x40: position += 4 + ReadU24(data, position + 1); return -1;
            case 0x5A: position += 9; return -1;
            default: throw new InvalidDataException($"CDT: nieznany blok 0x{id:X2} na pozycji {position - 1}.");
        }
    }

    private static int Take(byte[] data, ref int position, int length)
    {
        if (position + length > data.Length) throw new InvalidDataException("CDT: blok wychodzi poza plik.");
        position += length;
        return length;
    }

    private static int ReadU16(byte[] data, int at) => data[at] | (data[at + 1] << 8);
    private static int ReadU24(byte[] data, int at) => data[at] | (data[at + 1] << 8) | (data[at + 2] << 16);
    private static int ReadU32(byte[] data, int at) => data[at] | (data[at + 1] << 8) | (data[at + 2] << 16) | (data[at + 3] << 24);
}
