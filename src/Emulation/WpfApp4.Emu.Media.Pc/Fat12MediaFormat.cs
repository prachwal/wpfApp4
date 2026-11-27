using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Pc;

/// <summary>Surowe obrazy dyskietek PC z systemem plików FAT12 (.img, .ima, .dsk): 160 KB - 2,88 MB.</summary>
public sealed class Fat12MediaFormat : IMediaFormat
{
    private static readonly int[] Sizes = [163_840, 184_320, 327_680, 368_640, 737_280, 1_228_800, 1_474_560, 2_949_120];

    public string Id => "fat12";
    public string Name => "FAT12 (IMG/IMA/DSK)";
    public string System => "IBM PC / DOS";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".img", ".ima", ".dsk", ".flp"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (!Sizes.Contains(data.Length) || !Fat12Media.HasValidBootSector(data)) return 0;
        return Extensions.Any(extension => fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ? 80 : 50;
    }

    public IMediaImage Open(string fileName, byte[] data) => new Fat12Media(data);
}

/// <summary>Wolumen FAT12, FAT16 albo FAT32 (dyskietka, a z <c>partitionOffset</c> także partycja dysku twardego): katalog główny i podkatalogi (także długie nazwy VFAT), mapa sektorów (boot, FAT, katalog, pliki), podgląd tekstu.</summary>
public sealed class Fat12Media : IMediaImage, ILbaDiskImage
{
    private static readonly int[] LongNameOffsets = [1, 3, 5, 7, 9, 14, 16, 18, 20, 22, 24, 28, 30];
    private const int Fat32MinimumClusters = 65_525;
    private readonly byte[] _data;
    private readonly int _bytesPerSector, _sectorsPerCluster, _reserved, _fats, _rootEntries, _totalSectors, _sectorsPerFat, _sectorsPerTrack, _heads;
    private readonly int _rootSectors, _dataStart, _rootCluster;
    private readonly SectorInfo[] _map;
    private readonly List<MediaEntry> _entries = [];
    private readonly List<List<int>> _chains = [];
    private readonly List<(int FirstCluster, long Size, bool Directory)> _raw = [];
    private readonly List<KeyValuePair<string, string>> _properties = [];
    private readonly bool _fat16, _fat32;
    private readonly int _eoc;

    /// <param name="data">Cały obraz.</param>
    /// <param name="partitionOffset">Początek wolumenu w bajtach (0 dla dyskietki; dla dysku twardego początek partycji z MBR).</param>
    /// <param name="hardDisk">Dysk twardy: dopuszcza więcej głowic i większe klastry niż dyskietka.</param>
    /// <param name="extraProperties">Dodatkowe fakty do paska informacji (np. tablica partycji).</param>
    public Fat12Media(byte[] data, int partitionOffset = 0, bool hardDisk = false, IEnumerable<KeyValuePair<string, string>>? extraProperties = null)
    {
        if (partitionOffset > 0)
        {
            if (partitionOffset >= data.Length - 512 || !HasValidBootSector(data.AsSpan(partitionOffset), hardDisk)) throw new InvalidDataException("Partycja nie zaczyna się poprawnym sektorem startowym FAT.");
            var bps = BitConverter.ToUInt16(data, partitionOffset + 0x0B);
            int total = BitConverter.ToUInt16(data, partitionOffset + 0x13);
            if (total == 0) total = (int)BitConverter.ToUInt32(data, partitionOffset + 0x20);
            data = data.AsSpan(partitionOffset, (int)Math.Min((long)total * bps, data.Length - partitionOffset)).ToArray();
        }

        if (!HasValidBootSector(data, hardDisk)) throw new InvalidDataException("To nie jest obraz FAT12/FAT16 (nieprawidłowy sektor startowy).");
        _data = data;
        _bytesPerSector = BitConverter.ToUInt16(data, 0x0B);
        _sectorsPerCluster = data[0x0D];
        _reserved = BitConverter.ToUInt16(data, 0x0E);
        _fats = data[0x10];
        _rootEntries = BitConverter.ToUInt16(data, 0x11);
        _totalSectors = BitConverter.ToUInt16(data, 0x13);
        if (_totalSectors == 0) _totalSectors = (int)BitConverter.ToUInt32(data, 0x20);
        // FAT32 nie ma stałego katalogu głównego (0 wpisów) i ma 32-bitowy rozmiar FAT w BPB (0x24) zamiast 16-bitowego (0x16)
        _fat32 = _rootEntries == 0;
        _sectorsPerFat = _fat32 ? (int)BitConverter.ToUInt32(data, 0x24) : BitConverter.ToUInt16(data, 0x16);
        _sectorsPerTrack = BitConverter.ToUInt16(data, 0x18);
        _heads = BitConverter.ToUInt16(data, 0x1A);
        _rootCluster = _fat32 ? (int)BitConverter.ToUInt32(data, 0x2C) : 0;
        _rootSectors = ((_rootEntries * 32) + _bytesPerSector - 1) / _bytesPerSector;
        _dataStart = _reserved + (_fats * _sectorsPerFat) + _rootSectors;
        var clusters = (_totalSectors - _dataStart) / _sectorsPerCluster;
        if (_fat32 && clusters < Fat32MinimumClusters) throw new InvalidDataException($"Wolumen z BPB FAT32 ma tylko {clusters} klastrów (FAT32 wymaga co najmniej {Fat32MinimumClusters}).");
        _fat16 = !_fat32 && clusters >= 4085;   // wg Microsoftu: liczba klastrów decyduje o wariancie FAT
        _eoc = _fat32 ? 0x0FFFFFF8 : _fat16 ? 0xFFF0 : 0xFF0;
        _map = new SectorInfo[_totalSectors];
        for (var lba = 0; lba < _totalSectors; lba++) _map[lba] = lba < _dataStart ? new SectorInfo(SectorState.System, Note: SystemNote(lba)) : new SectorInfo(SectorState.Free);
        StartLba = partitionOffset / 512;
        Geometry = new DiskGeometryInfo(_totalSectors / (_sectorsPerTrack * _heads), _heads, _bytesPerSector, (_, _) => _sectorsPerTrack, FirstSector: 0);   // mapa i GetSector numerują sektory od 0
        ReadRoot();
        var free = 0;
        for (var cluster = 2; cluster < ClusterCount + 2; cluster++) if (Fat(cluster) == 0) free++;
        var oem = Encoding.ASCII.GetString(data, 3, 8).Trim();
        _properties.Add(new("Wariant", FormatName));
        _properties.Add(new("OEM", oem));
        _properties.Add(new("Etykieta", Title));
        _properties.Add(new("Geometria", $"{Geometry.Tracks} ścieżek × {_heads} stron × {_sectorsPerTrack} sektorów × {_bytesPerSector} B"));
        _properties.Add(new("Klaster", $"{_sectorsPerCluster * _bytesPerSector} B"));
        _properties.Add(new("Wolne", $"{free * _sectorsPerCluster * _bytesPerSector / 1024} KB"));
        if (_fat32) _properties.Add(new("FSInfo", DescribeFsInfo(data, free)));
        _properties.Add(new("Plików", _entries.Count(static e => e.Type != "DIR").ToString(CultureInfo.InvariantCulture)));
        if (extraProperties is not null) _properties.AddRange(extraProperties);
    }

    /// <summary>Sektor FSInfo (FAT32, zwykle sektor 1): sprawdza sygnatury i porównuje zapisany licznik wolnych klastrów z wynikiem skanowania FAT.</summary>
    private static string DescribeFsInfo(byte[] data, int free)
    {
        var at = BitConverter.ToUInt16(data, 0x30) * BitConverter.ToUInt16(data, 0x0B);
        if (at == 0 || at + 512 > data.Length || BitConverter.ToUInt32(data, at) != 0x41615252 || BitConverter.ToUInt32(data, at + 484) != 0x61417272 || BitConverter.ToUInt32(data, at + 508) != 0xAA550000)
            return "brak albo nieprawidłowy (zła sygnatura)";
        var recorded = BitConverter.ToUInt32(data, at + 488);
        if (recorded == 0xFFFFFFFF) return "licznik wolnych nieznany";
        return recorded == free ? "zgodny z FAT" : $"nieaktualny: {recorded} wolnych wg sektora, {free} wg FAT";
    }

    public static bool HasValidBootSector(ReadOnlySpan<byte> data, bool hardDisk = false)
    {
        if (data.Length < 512) return false;
        var bytesPerSector = data[0x0B] | (data[0x0C] << 8);
        var sectorsPerCluster = data[0x0D];
        var fats = data[0x10];
        var rootEntries = data[0x11] | (data[0x12] << 8);
        var spt = data[0x18] | (data[0x19] << 8);
        var heads = data[0x1A] | (data[0x1B] << 8);
        // FAT32: 0 wpisów w korzeniu, 0 w 16-bitowym rozmiarze FAT (0x16) i niezerowy 32-bitowy (0x24); tylko dyski twarde
        var fat32 = hardDisk && rootEntries == 0 && data[0x16] == 0 && data[0x17] == 0 && (data[0x24] | (data[0x25] << 8) | (data[0x26] << 16) | (data[0x27] << 24)) > 0;
        if (fat32) return bytesPerSector == 512 && sectorsPerCluster is 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128 && fats is 1 or 2 && spt is > 0 and <= 63 && heads is >= 1 and <= 255;
        if (hardDisk) return bytesPerSector == 512 && sectorsPerCluster is 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128 && fats is 1 or 2 && spt is > 0 and <= 63 && heads is >= 1 and <= 255 && rootEntries > 0;
        return bytesPerSector is 128 or 256 or 512 or 1024 && sectorsPerCluster is 1 or 2 or 4 or 8 or 16 && fats is 1 or 2 && spt is > 0 and <= 63 && heads is 1 or 2 && rootEntries > 0;
    }

    public string FormatName => _fat32 ? "FAT32" : _fat16 ? "FAT16" : "FAT12";
    public string System => "IBM PC / DOS";
    public string Title { get; private set; } = string.Empty;
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties => _properties;
    public IReadOnlyList<MediaEntry> Entries => _entries;
    public DiskGeometryInfo? Geometry { get; }
    public IReadOnlyList<TapeSegment> Segments { get; } = [];

    private int ClusterCount => (_totalSectors - _dataStart) / _sectorsPerCluster;

    private string SystemNote(int lba) => lba < _reserved ? "sektor startowy" : lba < _reserved + (_fats * _sectorsPerFat) ? "FAT" : "katalog główny";

    private int Lba(int side, int track, int sector) => (((track * _heads) + side) * _sectorsPerTrack) + (sector - 1);

    /// <summary>Pierwszy sektor wolumenu na dysku fizycznym (offset partycji / 512).</summary>
    public long StartLba { get; }

    public long ToLba(int side, int track, int sector) => Lba(side, track, sector + 1);

    public (int Side, int Track, int Sector)? FromLba(long lba)
    {
        if (lba < 0 || lba >= _totalSectors) return null;
        var perTrack = (long)_sectorsPerTrack;
        return ((int)((lba / perTrack) % _heads), (int)(lba / (perTrack * _heads)), (int)(lba % perTrack));
    }

    public SectorInfo GetSector(int side, int track, int sector)
    {
        var lba = Lba(side, track, sector + 1);
        return lba >= 0 && lba < _totalSectors ? _map[lba] : new SectorInfo(SectorState.Unknown);
    }

    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector)
    {
        var lba = Lba(side, track, sector + 1);
        return lba >= 0 && lba < _totalSectors ? _data.AsMemory(lba * _bytesPerSector, _bytesPerSector) : default;
    }

    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry)
    {
        if (entry.Index >= _chains.Count) return [];
        var result = new List<(int, int, int)>();
        foreach (var cluster in _chains[entry.Index])
        {
            for (var offset = 0; offset < _sectorsPerCluster; offset++)
            {
                var lba = _dataStart + ((cluster - 2) * _sectorsPerCluster) + offset;
                var track = lba / (_sectorsPerTrack * _heads);
                var side = lba / _sectorsPerTrack % _heads;
                result.Add((side, track, lba % _sectorsPerTrack));
            }
        }

        return result;
    }

    private int Fat(int cluster)
    {
        if (_fat32)
        {
            var offset32 = (_reserved * _bytesPerSector) + (cluster * 4);
            return offset32 + 3 >= _data.Length ? 0x0FFFFFFF : BitConverter.ToInt32(_data, offset32) & 0x0FFFFFFF;   // 28 bitów, starsze 4 są zarezerwowane
        }

        if (_fat16)
        {
            var offset16 = (_reserved * _bytesPerSector) + (cluster * 2);
            return offset16 + 1 >= _data.Length ? 0xFFFF : _data[offset16] | (_data[offset16 + 1] << 8);
        }

        var offset = (_reserved * _bytesPerSector) + (cluster * 3 / 2);
        if (offset + 1 >= _data.Length) return 0xFFF;
        var value = _data[offset] | (_data[offset + 1] << 8);
        return (cluster & 1) == 0 ? value & 0xFFF : value >> 4;
    }

    private List<int> ClusterChain(int first)
    {
        var chain = new List<int>();
        var cluster = first;
        while (cluster >= 2 && cluster < _eoc && chain.Count <= ClusterCount && !chain.Contains(cluster))
        {
            chain.Add(cluster);
            cluster = Fat(cluster);
        }

        return chain;
    }

    private void ReadRoot()
    {
        if (_fat32)
        {
            // FAT32: katalog główny to łańcuch klastrów od numeru zapisanego w BPB
            var chain = ClusterChain(_rootCluster);
            foreach (var cluster in chain)
                for (var offset = 0; offset < _sectorsPerCluster; offset++)
                {
                    var lba = _dataStart + ((cluster - 2) * _sectorsPerCluster) + offset;
                    if (lba < _totalSectors) _map[lba] = new SectorInfo(SectorState.System, Note: "katalog główny");
                }

            ReadDirectory(ReadClusters(chain), string.Empty, 0);
            return;
        }

        var rootStart = (_reserved + (_fats * _sectorsPerFat)) * _bytesPerSector;
        ReadDirectory(_data.AsSpan(rootStart, _rootEntries * 32), string.Empty, 0);
    }

    /// <summary>Połączona zawartość klastrów łańcucha (katalogi); brakujące końcowe bajty obciętego obrazu zostają zerami.</summary>
    private byte[] ReadClusters(List<int> chain)
    {
        var clusterBytes = _sectorsPerCluster * _bytesPerSector;
        var content = new byte[chain.Count * clusterBytes];
        for (var index = 0; index < chain.Count; index++)
        {
            var offset = (_dataStart + ((chain[index] - 2) * _sectorsPerCluster)) * _bytesPerSector;
            var count = Math.Min(clusterBytes, _data.Length - offset);
            if (count > 0) Buffer.BlockCopy(_data, offset, content, index * clusterBytes, count);
        }

        return content;
    }

    private void ReadDirectory(ReadOnlySpan<byte> data, string prefix, int depth)
    {
        // fragmenty długiej nazwy VFAT (zapisywane od ostatniego fragmentu) zbieramy do najbliższego wpisu 8.3 z pasującą sumą kontrolną
        var longParts = new List<(int Order, string Text)>();
        byte longChecksum = 0;
        for (var slot = 0; slot < data.Length / 32; slot++)
        {
            var entry = data.Slice(slot * 32, 32);
            if (entry[0] == 0) break;
            if (entry[0] == 0xE5) { longParts.Clear(); continue; }   // skasowany
            if (entry[11] == 0x0F)
            {
                if ((entry[0] & 0x40) != 0) { longParts.Clear(); longChecksum = entry[13]; }
                longParts.Add((entry[0] & 0x1F, LongNamePart(entry)));
                continue;
            }

            var attributes = entry[11];
            if ((attributes & 0x08) != 0) { Title = Encoding.Latin1.GetString(entry[..11]).Trim(); longParts.Clear(); continue; }
            var name = Encoding.Latin1.GetString(entry[..8]).TrimEnd();
            var extension = Encoding.Latin1.GetString(entry.Slice(8, 3)).TrimEnd();
            var shortName = name + (extension.Length > 0 ? "." + extension : string.Empty);
            var useLong = longParts.Count > 0 && longChecksum == ShortChecksum(entry[..11]);
            var label = useLong ? string.Concat(longParts.OrderBy(static part => part.Order).Select(static part => part.Text)) : shortName;
            longParts.Clear();
            if (name is "." or "..") continue;
            var full = prefix + label;
            var directory = (attributes & 0x10) != 0;
            var firstCluster = entry[26] | (entry[27] << 8) | (_fat32 ? (entry[20] | (entry[21] << 8)) << 16 : 0);
            var size = BitConverter.ToUInt32(entry[28..]);
            var index = _entries.Count;
            var chain = ClusterChain(firstCluster);
            _chains.Add(chain);
            _raw.Add((firstCluster, size, directory));
            foreach (var cluster in chain)
                for (var offset = 0; offset < _sectorsPerCluster; offset++)
                {
                    var lba = _dataStart + ((cluster - 2) * _sectorsPerCluster) + offset;
                    if (lba < _totalSectors) _map[lba] = new SectorInfo(directory ? SectorState.System : SectorState.Used, index, directory ? "podkatalog" : null);
                }

            var date = BitConverter.ToUInt16(entry[24..]);
            var stamp = date == 0 ? string.Empty : $"{1980 + (date >> 9)}-{(date >> 5) & 0xF:D2}-{date & 0x1F:D2}";
            var attributeText = new string([(attributes & 1) != 0 ? 'R' : '-', (attributes & 2) != 0 ? 'H' : '-', (attributes & 4) != 0 ? 'S' : '-', (attributes & 0x20) != 0 ? 'A' : '-']);
            var shortNote = useLong ? $"8.3 {shortName}, " : string.Empty;
            var type = directory ? "DIR" : useLong ? Path.GetExtension(label).TrimStart('.').ToUpperInvariant() : extension.ToUpperInvariant();
            _entries.Add(new MediaEntry(index, full, type, directory ? 0 : size, $"{shortNote}{attributeText} {stamp} klaster {firstCluster}".Trim()));
            if (directory && depth < 8 && chain.Count > 0) ReadDirectory(ReadClusters(chain), full + "\\", depth + 1);
        }
    }

    /// <summary>Tekst jednego fragmentu długiej nazwy (13 znaków UTF-16 w polach 1-10, 14-25, 28-31); kończy się zerem.</summary>
    private static string LongNamePart(ReadOnlySpan<byte> entry)
    {
        var text = new StringBuilder(13);
        foreach (var offset in LongNameOffsets)
        {
            var code = entry[offset] | (entry[offset + 1] << 8);
            if (code is 0 or 0xFFFF) break;
            text.Append((char)code);
        }

        return text.ToString();
    }

    /// <summary>Suma kontrolna nazwy 8.3 zapisywana w każdym fragmencie długiej nazwy (algorytm z dokumentacji VFAT).</summary>
    private static byte ShortChecksum(ReadOnlySpan<byte> shortName)
    {
        byte sum = 0;
        foreach (var value in shortName) sum = (byte)(((sum & 1) != 0 ? 0x80 : 0) + (sum >> 1) + value);
        return sum;
    }

    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry)
    {
        if (entry.Index >= _chains.Count || _raw[entry.Index].Directory) return default;
        var result = new byte[_raw[entry.Index].Size];
        var written = 0;
        foreach (var cluster in _chains[entry.Index])
        {
            var offset = (_dataStart + ((cluster - 2) * _sectorsPerCluster)) * _bytesPerSector;
            var count = Math.Min(_sectorsPerCluster * _bytesPerSector, result.Length - written);
            if (count <= 0 || offset + count > _data.Length) break;
            Buffer.BlockCopy(_data, offset, result, written, count);
            written += count;
        }

        return result;
    }

    public MediaPreview Preview(MediaEntry entry)
    {
        var bytes = ReadEntry(entry);
        var span = bytes.Span;
        var title = $"{entry.Name} ({span.Length} B)";
        if (entry.Type == "DIR") return new MediaPreview(title, "Podkatalog.", "Opis", bytes);
        if (span.Length == 0) return new MediaPreview(title, "(pusty plik)", "Opis", bytes);
        if (IsText(span)) return new MediaPreview(title, Encoding.Latin1.GetString(span).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\u001a", string.Empty, StringComparison.Ordinal), "Tekst (DOS)", bytes);
        if (entry.Type is "COM" or "EXE") return new MediaPreview(title, entry.Type == "EXE" && span.Length > 1 && span[0] == 'M' && span[1] == 'Z' ? "Program EXE (nagłówek MZ)." : "Program DOS.", "Opis", bytes);
        return new MediaPreview(title, string.Empty, string.Empty, bytes);
    }

    private static bool IsText(ReadOnlySpan<byte> data)
    {
        var sample = data[..Math.Min(data.Length, 1024)];
        var printable = 0;
        foreach (var value in sample) if (value is 9 or 10 or 13 or 26 or (>= 32 and < 127) or >= 0xA0) printable++;
        return printable * 100 >= sample.Length * 95;
    }
}
