namespace WpfApp4.Emu.Abstractions.Media;

/// <summary>Rodzaj nośnika: dyskietka/dysk (sektory) albo taśma (strumień impulsów lub bloków).</summary>
public enum MediaKind { Disk, Tape }

/// <summary>Stan sektora na mapie dysku.</summary>
public enum SectorState
{
    /// <summary>Sektor poza obrazem albo nieopisany.</summary>
    Unknown,
    Free,
    /// <summary>Zajęty przez plik (<see cref="SectorInfo.EntryIndex"/> wskazuje który).</summary>
    Used,
    /// <summary>Struktury systemu plików: BAM, katalog, boot, FAT.</summary>
    System,
    /// <summary>Sektor z błędem odczytu (bajty błędów obrazu).</summary>
    Bad,
}

/// <summary>Opis jednego sektora: stan i (dla zajętych) numer wpisu katalogu, do którego należy.</summary>
public readonly record struct SectorInfo(SectorState State, int EntryIndex = -1, string? Note = null);

/// <summary>Plik widoczny w systemie plików nośnika albo blok/program na taśmie.</summary>
/// <param name="Index">Stały numer wpisu w obrębie obrazu (do mapy sektorów i odczytu).</param>
/// <param name="Name">Nazwa w postaci czytelnej (np. PETSCII zamieniony na ASCII).</param>
/// <param name="Type">Typ pliku wg systemu (PRG, SEQ, TXT, DIR, „blok danych”…).</param>
/// <param name="Size">Rozmiar w bajtach (0, gdy nieznany).</param>
/// <param name="Detail">Dodatkowa informacja: bloki, adres ładowania, atrybuty, czas na taśmie.</param>
public sealed record MediaEntry(int Index, string Name, string Type, long Size, string Detail = "");

/// <summary>Geometria dysku do rysowania mapy: liczba ścieżek, stron i sektorów na ścieżce (może się zmieniać wzdłuż ścieżek jak w 1541).</summary>
public sealed record DiskGeometryInfo(int Tracks, int Sides, int SectorSize, Func<int, int, int> SectorsOnTrack, int FirstTrack = 0, int FirstSector = 0)
{
    public long TotalSectors
    {
        get
        {
            long total = 0;
            for (var side = 0; side < Sides; side++)
                for (var track = FirstTrack; track < FirstTrack + Tracks; track++) total += SectorsOnTrack(side, track);
            return total;
        }
    }
}

/// <summary>Odcinek taśmy do wizualizacji osi czasu (leader, dane, cisza).</summary>
public sealed record TapeSegment(TimeSpan Start, TimeSpan Length, string Kind, string Description = "");

/// <summary>Podgląd zawartości wpisu: tekst (listing BASIC, tekst PETSCII/ASCII) i surowe bajty (hex).</summary>
/// <param name="Title">Nagłówek podglądu.</param>
/// <param name="Text">Czytelna reprezentacja; pusta, gdy zawartość jest binarna.</param>
/// <param name="TextKind">Opis reprezentacji: „Listing BASIC”, „Tekst”, „Katalog”.</param>
/// <param name="Raw">Surowe bajty wpisu (do widoku hex).</param>
public sealed record MediaPreview(string Title, string Text, string TextKind, ReadOnlyMemory<byte> Raw);

/// <summary>Obraz nośnika otwarty do przeglądania (tylko odczyt). Implementacja zależy od systemu i formatu pliku.</summary>
public interface IMediaImage
{
    /// <summary>Format pliku obrazu, np. „D64”.</summary>
    string FormatName { get; }

    /// <summary>System docelowy, np. „Commodore 64/128”.</summary>
    string System { get; }

    /// <summary>Etykieta nośnika (nazwa dysku, nazwa taśmy); może być pusta.</summary>
    string Title { get; }

    MediaKind Kind { get; }

    /// <summary>Krótkie fakty o obrazie (identyfikator, DOS, wolne bloki…) do paska informacji.</summary>
    IReadOnlyList<KeyValuePair<string, string>> Properties { get; }

    IReadOnlyList<MediaEntry> Entries { get; }

    /// <summary>Geometria dysku; null dla taśm.</summary>
    DiskGeometryInfo? Geometry { get; }

    /// <summary>Opis sektora (tylko dyski): stan i właściciel.</summary>
    SectorInfo GetSector(int side, int track, int sector);

    /// <summary>Sektory należące do wpisu w kolejności odczytu (podświetlanie na mapie); puste dla taśm.</summary>
    IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry);

    /// <summary>Surowe bajty sektora (tylko dyski); pusta pamięć, gdy sektor poza obrazem.</summary>
    ReadOnlyMemory<byte> ReadSector(int side, int track, int sector);

    /// <summary>Odcinki osi czasu (tylko taśmy); puste dla dysków.</summary>
    IReadOnlyList<TapeSegment> Segments { get; }

    /// <summary>Zawartość wpisu jako surowe bajty.</summary>
    ReadOnlyMemory<byte> ReadEntry(MediaEntry entry);

    /// <summary>Podgląd wpisu zgodny z systemem (np. listing BASIC dla PRG).</summary>
    MediaPreview Preview(MediaEntry entry);
}

/// <summary>Obraz nośnika umożliwiający zapis i usuwanie plików.</summary>
public interface IWritableMediaImage : IMediaImage
{
    byte[] RawBytes { get; }

    bool WriteFile(string name, ReadOnlySpan<byte> data, string? fileType = null);

    bool DeleteFile(string name);
}

/// <summary>Format umożliwiający utworzenie nowego, sformatowanego obrazu nośnika.</summary>
public interface ICreatableMediaFormat : IMediaFormat
{
    byte[] CreateImage(string volumeName, int blocks = 0);
}

/// <summary>Format obrazu nośnika: rozpoznaje plik i otwiera go. Dla każdego systemu/formatu jest osobna implementacja.</summary>
public interface IMediaFormat
{
    /// <summary>Stały identyfikator (np. „d64”).</summary>
    string Id { get; }

    string Name { get; }

    string System { get; }

    MediaKind Kind { get; }

    /// <summary>Rozszerzenia z kropką, np. „.d64”.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Pewność rozpoznania 0-100 (0 = to nie ten format); rozstrzyga rozszerzenie, rozmiar i nagłówek.</summary>
    int Probe(string fileName, ReadOnlySpan<byte> data);

    /// <summary>Otwiera obraz; rzuca <see cref="InvalidDataException"/> dla uszkodzonych danych.</summary>
    IMediaImage Open(string fileName, byte[] data);
}

/// <summary>Opis partycji w obrazie dysku z tablicą partycji (np. MBR, Amiga RDB, Atari AHDI).</summary>
public readonly record struct MediaPartitionInfo(int Number, string TypeName, long StartLba, long Sectors, string? Name = null);

/// <summary>Format z kilkoma wolumenami (dysk twardy z tablicą MBR): <c>partition</c> 1-4 wybiera wpis tablicy, 0 = pierwszy obsługiwany wolumen.</summary>
public interface IMediaPartitionFormat : IMediaFormat
{
    IReadOnlyList<MediaPartitionInfo> ReadPartitions(ReadOnlySpan<byte> data);

    IMediaImage OpenPartition(string fileName, byte[] data, int partition);
}

/// <summary>Obraz dysku z liniową numeracją sektorów (LBA) i znanym położeniem na nośniku fizycznym, np. wolumen FAT w partycji MBR.
/// LBA względne liczy się od pierwszego sektora obrazu; <see cref="StartLba"/> podaje, gdzie obraz zaczyna się na nośniku.</summary>
public interface ILbaDiskImage
{
    /// <summary>Pierwszy sektor obrazu na nośniku fizycznym (LBA z tablicy MBR); 0 dla dyskietki.</summary>
    long StartLba { get; }

    /// <summary>LBA względne (od początku obrazu) sektora o podanych stronie, ścieżce i sektorze (numeracja jak na mapie: od 0).</summary>
    long ToLba(int side, int track, int sector);

    /// <summary>Strona, ścieżka i sektor (numeracja jak na mapie: od 0) dla LBA względnego; null poza obrazem.</summary>
    (int Side, int Track, int Sector)? FromLba(long lba);
}

/// <summary>Zbiór formatów: wybiera najlepiej pasujący i buduje filtr okna wyboru pliku.</summary>
public sealed class MediaFormatRegistry(IEnumerable<IMediaFormat> formats)
{
    public IReadOnlyList<IMediaFormat> Formats { get; } = [.. formats.DistinctBy(static f => f.Id, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Filtr okna „Otwórz”: wszystkie obsługiwane + osobna pozycja na format + „Wszystkie pliki”.</summary>
    public string FileFilter
    {
        get
        {
            var all = Formats.SelectMany(static format => format.Extensions).Distinct(StringComparer.OrdinalIgnoreCase).Select(static e => "*" + e).ToList();
            var parts = new List<string> { $"Obrazy dysków i taśm|{string.Join(';', all)}" };
            parts.AddRange(Formats.Select(static format => $"{format.System}: {format.Name}|{string.Join(';', format.Extensions.Select(static e => "*" + e))}"));
            parts.Add("Wszystkie pliki|*.*");
            return string.Join('|', parts);
        }
    }

    /// <summary>Format o największej pewności rozpoznania albo null.</summary>
    public IMediaFormat? Detect(string fileName, ReadOnlySpan<byte> data)
    {
        IMediaFormat? best = null;
        var bestScore = 0;
        foreach (var format in Formats)
        {
            var score = format.Probe(fileName, data);
            if (score > bestScore) { best = format; bestScore = score; }
        }

        return best;
    }

    /// <param name="partition">Dla formatów z partycjami (<see cref="IMediaPartitionFormat"/>): 0 = pierwsza obsługiwana, 1-4 = wpis MBR; dla pozostałych musi być 0.</param>
    public IMediaImage Open(string path, int partition = 0) =>
        Open(Path.GetFileName(path), File.ReadAllBytes(path), partition);

    /// <summary>Otwiera obraz nośnika z bufora w pamięci.</summary>
    public IMediaImage Open(string fileName, byte[] data, int partition = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        var name = Path.GetFileName(fileName);
        var format = Detect(name, data) ?? throw new InvalidDataException("Nie rozpoznano formatu obrazu (obsługiwane: " + string.Join(", ", Formats.Select(static f => f.Name)) + ").");
        if (format is IMediaPartitionFormat partitioned) return partitioned.OpenPartition(name, data, partition);
        if (partition != 0) throw new InvalidDataException($"Format {format.Name} nie ma partycji; parametr partition dotyczy tylko dysków twardych z tablicą MBR.");
        return format.Open(name, data);
    }
}
