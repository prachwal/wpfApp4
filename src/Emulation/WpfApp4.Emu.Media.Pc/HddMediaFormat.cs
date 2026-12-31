using System.Globalization;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Pc;

/// <summary>Obraz dysku twardego PC z tablicą partycji MBR; otwiera pierwszą partycję FAT12/FAT16/FAT32 (np. images/ibm-pc-5150/freedos-hdd-10mb.img).</summary>
public sealed class HddMediaFormat : IMediaPartitionFormat
{
    private const int MinimumSize = 1_048_576;
    private const int MaximumSize = 1 << 30;

    public string Id => "pc-hdd";
    public string Name => "Dysk twardy MBR + FAT12/16 (IMG/HDD)";
    public string System => "IBM PC / DOS";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".img", ".hdd", ".hd", ".dsk", ".ima"];

    /// <summary>Partycja z tablicy MBR: numer 1-4, typ, pierwszy sektor i liczba sektorów.</summary>
    public readonly record struct Partition(int Number, byte Type, long StartLba, long Sectors)
    {
        public bool IsFat => Type is 0x01 or 0x04 or 0x06 or 0x0B or 0x0C or 0x0E;
        public string TypeName => Type switch { 0x01 => "FAT12", 0x04 => "FAT16 <32 MB", 0x06 => "FAT16", 0x0E => "FAT16 LBA", 0x0B => "FAT32", 0x0C => "FAT32 LBA", 0x07 => "NTFS/exFAT (nieobsługiwany)", 0x83 => "Linux", _ => $"typ 0x{Type:X2}" };
    }

    /// <summary>Niepuste wpisy tablicy partycji jako generyczny opis dla przeglądarek nośników.</summary>
    IReadOnlyList<MediaPartitionInfo> IMediaPartitionFormat.ReadPartitions(ReadOnlySpan<byte> data) =>
        [.. ReadPartitions(data).Select(static p => new MediaPartitionInfo(p.Number, p.TypeName, p.StartLba, p.Sectors))];

    /// <summary>Niepuste wpisy tablicy partycji; pusta lista, gdy brak sygnatury 55AA.</summary>
    public static IReadOnlyList<Partition> ReadPartitions(ReadOnlySpan<byte> data)
    {
        if (data.Length < 512 || data[0x1FE] != 0x55 || data[0x1FF] != 0xAA) return [];
        var result = new List<Partition>();
        for (var index = 0; index < 4; index++)
        {
            var entry = data.Slice(0x1BE + (index * 16), 16);
            var sectors = BitConverter.ToUInt32(entry[12..]);
            if (entry[4] != 0 && sectors > 0) result.Add(new Partition(index + 1, entry[4], BitConverter.ToUInt32(entry[8..]), sectors));
        }

        return result;
    }

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length is < MinimumSize or > MaximumSize) return 0;
        var first = ReadPartitions(data).FirstOrDefault(static p => p.IsFat);
        if (first.Number == 0 || first.StartLba * 512 + 512 > data.Length || !Fat12Media.HasValidBootSector(data[(int)(first.StartLba * 512)..], hardDisk: true)) return 0;
        return Extensions.Any(extension => fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ? 90 : 60;
    }

    /// <summary>Otwiera pierwszą obsługiwaną partycję (jak <see cref="IMediaPartitionFormat.OpenPartition"/> z numerem 0).</summary>
    public IMediaImage Open(string fileName, byte[] data) => OpenPartition(fileName, data, 0);

    /// <summary>Otwiera partycję o numerze wpisu MBR 1-4 albo (0) pierwszą partycję FAT. Brak wpisu, typ nieobsługiwany albo partycja poza obrazem to <see cref="InvalidDataException"/> z opisem.</summary>
    public IMediaImage OpenPartition(string fileName, byte[] data, int partition)
    {
        if (partition is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(partition), $"Numer partycji musi być 0 (pierwsza FAT) albo 1-4, podano {partition}.");
        var partitions = ReadPartitions(data);
        var chosen = partition == 0 ? partitions.FirstOrDefault(static p => p.IsFat) : partitions.FirstOrDefault(p => p.Number == partition);
        if (chosen.Number == 0)
        {
            var available = partitions.Count == 0 ? "tablica MBR nie ma wpisów" : "niepuste wpisy: " + string.Join(", ", partitions.Select(static p => p.Number));
            throw new InvalidDataException(partition == 0
                ? $"Brak partycji FAT12/FAT16 w tablicy MBR (obsługiwane typy: 01, 04, 06, 0B, 0C, 0E); {available}."
                : $"Brak partycji {partition} w tablicy MBR ({available}).");
        }

        if (!chosen.IsFat) throw new InvalidDataException($"Partycja {chosen.Number} ma typ {chosen.TypeName} (0x{chosen.Type:X2}), nieobsługiwany; obsługiwane: FAT12, FAT16, FAT32 (typy 01, 04, 06, 0B, 0C, 0E).");
        if ((chosen.StartLba + chosen.Sectors) * 512 > data.Length) throw new InvalidDataException($"Partycja {chosen.Number} wykracza poza koniec obrazu (obraz obcięty?).");
        var summary = string.Join("; ", partitions.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Number}: {p.TypeName}, {p.Sectors * 512 / 1024 / 1024} MB, od sektora {p.StartLba}")));
        KeyValuePair<string, string>[] extra =
        [
            new("Dysk", $"{data.Length / 1024 / 1024} MB, MBR"),
            new("Partycje", summary),
            new("Otwarta partycja", chosen.Number.ToString(CultureInfo.InvariantCulture)),
        ];
        return new Fat12Media(data, checked((int)(chosen.StartLba * 512)), hardDisk: true, extra);
    }
}
