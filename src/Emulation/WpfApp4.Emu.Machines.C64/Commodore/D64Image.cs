using System.IO;
using System.Text;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Obraz dyskietki 1541 (D64, 35 lub 40 ścieżek, z bajtami błędów lub bez): odczyt katalogu, zapis i kasowanie plików CBM.</summary>
public sealed class D64Image
{
    public const int SectorSize = 256;
    public const int StandardSize = 174_848;
    public const int DirectoryTrack = 18;
    // The 1541 DOS BAM has entries for tracks 1-35 ($04-$8F). Entries for 36-40 would overlap the disk name and ID, and 40-track
    // extensions each keep their own BAM elsewhere, so the extra tracks can be read but are never allocated or counted.
    private const int BamTracks = 35;
    private static readonly int[] Sizes = [174_848, 175_531, 196_608, 197_376];
    private readonly byte[] _data;
    private readonly int[] _trackOffset;
    private readonly int _sectorStride;

    public D64Image(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!Sizes.Contains(data.Length)) throw new InvalidDataException($"Obraz ma {data.Length} B – to nie jest D64 (oczekiwano {string.Join(" / ", Sizes)} B).");
        _data = data;
        Tracks = data.Length >= 196_608 ? 40 : 35;
        _sectorStride = data.Length == (Tracks == 35 ? 175_531 : 197_376) ? SectorSize + 1 : SectorSize;
        _trackOffset = new int[Tracks + 2];
        for (var track = 1; track <= Tracks; track++) _trackOffset[track + 1] = _trackOffset[track] + (SectorsIn(track) * _sectorStride);
        var dataBlocks = 0;
        for (var track = 1; track <= BamTracks; track++) if (track != DirectoryTrack) dataBlocks += SectorsIn(track);
        MaxFileBytes = dataBlocks * (SectorSize - 2); // every data block of the disk, 254 payload bytes each
    }

    public int Tracks { get; }

    /// <summary>The most bytes one file can hold: every data block of tracks 1-35 outside the directory track, 254 bytes each.</summary>
    public int MaxFileBytes { get; }

    /// <summary>Obraz zawiera po jednym bajcie błędu na sektor (warianty 175 531 / 197 376 B).</summary>
    public bool HasErrorBytes => _sectorStride != SectorSize;

    public (byte Id1, byte Id2) DiskId
    {
        get
        {
            var bam = Sector(DirectoryTrack, 0);
            return (bam[0xA2], bam[0xA3]);
        }
    }

    /// <summary>True, gdy obraz zmieniono od ostatniego <see cref="Save"/>.</summary>
    public bool IsDirty { get; private set; }

    internal void RestoreDirtyFlag(bool dirty) => IsDirty = dirty;

    /// <summary>Zwraca kopię surowych bajtów obrazu D64.</summary>
    public byte[] ToBytes() => [.. _data];

    /// <summary>Pusty, sformatowany obraz z BAM, katalogiem i nazwą dyskietki.</summary>
    public static D64Image CreateBlank(int tracks = 35, string diskName = "BLANK")
    {
        if (tracks is not (35 or 40)) throw new ArgumentOutOfRangeException(nameof(tracks), "D64 ma 35 albo 40 ścieżek.");
        var sectors = 0;
        for (var track = 1; track <= tracks; track++) sectors += SectorsIn(track);
        var image = new D64Image(new byte[sectors * SectorSize]);
        image.InitializeBlank(diskName);
        return image;
    }

    private void InitializeBlank(string diskName)
    {
        var bam = Sector(DirectoryTrack, 0);
        bam.Clear();
        bam[0] = DirectoryTrack;
        bam[1] = 1;
        bam[2] = 0x41;
        for (var track = 1; track <= BamTracks; track++)
        {
            bam[track * 4] = (byte)SectorsIn(track);
            for (var sector = 0; sector < SectorsIn(track); sector++) SetBamBit(bam, track, sector, true);
        }
        bam[DirectoryTrack * 4] = (byte)(SectorsIn(DirectoryTrack) - 2);
        SetBamBit(bam, DirectoryTrack, 0, false);
        SetBamBit(bam, DirectoryTrack, 1, false);
        bam.Slice(0x90, 16).Fill(0xA0);
        PetsciiName(diskName).CopyTo(bam[0x90..]);
        bam[0xA2] = (byte)'0';
        bam[0xA3] = (byte)'1';
        bam[0xA5] = (byte)'2';
        bam[0xA6] = (byte)'A';
        var directory = Sector(DirectoryTrack, 1);
        directory.Clear();
        directory[0] = 0;
        directory[1] = 0xFF;
    }

    /// <summary>Wirtualna dyskietka z jednym plikiem PRG (dwa pierwsze bajty = adres ładowania), tak by LOAD"*",8,1 go wczytał.</summary>
    public static D64Image FromPrg(string name, ReadOnlySpan<byte> prg)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var image = CreateBlank(35, stem);
        image.WriteFile(stem, prg);
        return image;
    }

    internal static byte[] PetsciiName(string name)
    {
        // Nazwa CBM może zawierać kropkę: "PROG.1" i "PROG.2" to różne pliki.
        return [.. name.ToUpperInvariant().Where(static c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or ' ' or '-' or '.').Take(16).Select(static c => (byte)c)];
    }

    public static D64Image Open(string path) => new(File.ReadAllBytes(path));

    public static int SectorsIn(int track) => track switch { <= 17 => 21, <= 24 => 19, <= 30 => 18, _ => 17 };

    public enum FileType : byte { Seq = 1, Prg = 2, Usr = 3, Rel = 4 }

    public sealed record Entry(byte[] Name, int Blocks, int Track, int Sector, FileType Type,
        int SideSectorTrack = 0, int SideSector = 0, byte RecordLength = 0);

    private Span<byte> Sector(int track, int sector)
    {
        if (track < 1 || track > Tracks || sector < 0 || sector >= SectorsIn(track)) throw new InvalidDataException($"Sektor {track}/{sector} poza obrazem.");
        return _data.AsSpan(_trackOffset[track] + (sector * _sectorStride), SectorSize);
    }

    /// <summary>Returns the 256 data bytes stored at a physical D64 track/sector address.</summary>
    public byte[] ReadSector(int track, int sector) => Sector(track, sector).ToArray();

    internal void PatchSectors(IReadOnlyDictionary<(int Track, int Sector), byte[]> patches)
    {
        ArgumentNullException.ThrowIfNull(patches);
        if (patches.Count == 0) return;

        foreach (var (address, data) in patches)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (data.Length != SectorSize) throw new InvalidDataException("A D64 sector patch must contain exactly 256 bytes.");
            _ = Sector(address.Track, address.Sector);
        }

        foreach (var (address, data) in patches)
            data.CopyTo(Sector(address.Track, address.Sector));
        IsDirty = true;
    }

    /// <summary>Wszystkie zamknięte wpisy z katalogu; nazwy są w PETSCII bez dopełnienia $A0.</summary>
    public IReadOnlyList<Entry> DirectoryEntries()
    {
        var entries = new List<Entry>();
        int track = DirectoryTrack, sector = 1;
        for (var guard = 0; track != 0 && guard < 64; guard++)
        {
            var data = Sector(track, sector);
            for (var slot = 0; slot < 8; slot++)
            {
                var entry = data.Slice(slot * 32, 32);
                if ((entry[2] & 0x80) == 0 || (entry[2] & 0x07) is < 1 or > 4) continue;
                entries.Add(new Entry(entry[5..21].ToArray().TakeWhile(static b => b != 0xA0).ToArray(), entry[30] | (entry[31] << 8),
                    entry[3], entry[4], (FileType)(entry[2] & 0x07), entry[21], entry[22], entry[23]));
            }
            (track, sector) = (data[0], data[1]);
        }
        return entries;
    }

    /// <summary>Wpisy PRG z katalogu, zachowane dla ścieżki KERNAL LOAD.</summary>
    public IReadOnlyList<Entry> Directory() => DirectoryEntries().Where(static entry => entry.Type == FileType.Prg).ToArray();

    /// <summary>Zawartość łańcucha pliku. Wpisy PRG zawierają dwubajtowy adres ładowania na początku.</summary>
    public byte[] ReadFile(Entry entry)
    {
        var result = new List<byte>();
        int track = entry.Track, sector = entry.Sector;
        for (var guard = 0; track != 0 && guard < 800; guard++)
        {
            var data = Sector(track, sector);
            var last = data[0] == 0;
            result.AddRange(data.Slice(2, last ? Math.Max(data[1] - 1, 0) : 254));
            (track, sector) = (data[0], data[1]);
        }
        return [.. result];
    }

    /// <summary>Reads the remainder of one fixed-length REL record through the directory's side-sector index.</summary>
    /// <param name="entry">A REL directory entry.</param>
    /// <param name="recordNumber">One-based record number.</param>
    /// <param name="bytePosition">One-based byte position within the record.</param>
    /// <returns>Bytes from the requested position to the end of the record, or <see langword="null"/> when its side-sector/data pointer is absent.</returns>
    public byte[]? ReadRelativeRecord(Entry entry, int recordNumber, int bytePosition = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Type != FileType.Rel) throw new ArgumentException("The entry is not a REL file.", nameof(entry));
        ArgumentOutOfRangeException.ThrowIfLessThan(recordNumber, 1);
        if (entry.RecordLength is 0 or > 254) throw new InvalidDataException("REL entry has an invalid record length.");
        if (bytePosition < 1 || bytePosition > entry.RecordLength) throw new ArgumentOutOfRangeException(nameof(bytePosition));
        if (entry.SideSectorTrack == 0) return null;

        var recordStart = checked(((long)recordNumber - 1) * entry.RecordLength + bytePosition - 1);
        var result = new byte[entry.RecordLength - bytePosition + 1];
        var sideTrack = entry.SideSectorTrack;
        var sideSector = entry.SideSector;
        var sideIndex = 0;
        var activeSideData = default(ReadOnlySpan<byte>);
        for (var index = 0; index < result.Length; index++)
        {
            var absolute = recordStart + index;
            var dataBlock = (int)(absolute / 254);
            var byteInBlock = (int)(absolute % 254);
            var group = dataBlock / 120;
            while (sideIndex < group)
            {
                var side = Sector(sideTrack, sideSector);
                (sideTrack, sideSector) = (side[0], side[1]);
                if (sideTrack == 0) return null;
                sideIndex++;
                activeSideData = default;
            }

            var dataPointer = 16 + ((dataBlock % 120) * 2);
            if (activeSideData.IsEmpty) activeSideData = Sector(sideTrack, sideSector);
            var dataTrack = activeSideData[dataPointer];
            var dataSector = activeSideData[dataPointer + 1];
            if (dataTrack == 0) return null;
            result[index] = Sector(dataTrack, dataSector)[2 + byteInBlock];
        }
        return result;
    }

    /// <summary>Szuka pliku po nazwie z wzorcami: <c>*</c> (reszta nazwy) i <c>?</c> (jeden znak).</summary>
    public Entry? Find(ReadOnlySpan<byte> pattern)
    {
        foreach (var entry in Directory()) if (Matches(pattern, entry.Name)) return entry;
        return null;
    }

    /// <summary>Dopasowanie nazwy CBM DOS: <c>*</c> (reszta nazwy) i <c>?</c> (jeden znak).</summary>
    public static bool Matches(ReadOnlySpan<byte> pattern, byte[] name)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == (byte)'*') return true;
            if (i >= name.Length || (pattern[i] != (byte)'?' && pattern[i] != name[i])) return false;
        }
        return pattern.Length == name.Length;
    }

    public int FreeBlocks()
    {
        var bam = Sector(DirectoryTrack, 0);
        var free = 0;
        for (var track = 1; track <= BamTracks; track++) if (track != DirectoryTrack) free += bam[track * 4];
        return free;
    }

    /// <summary>Zapisuje obraz na dysk hosta.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        // Write beside the target, then swap it in: a failed write leaves the previous image intact. A symbolic link is followed,
        // so the link stays and its target gets the data. File.Replace keeps the permissions and attributes of the old file.
        var target = Path.GetFullPath(path);
        var exists = File.Exists(target);
        if (exists) target = File.ResolveLinkTarget(target, returnFinalTarget: true)?.FullName ?? target;
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        var committed = false;
        try
        {
            File.WriteAllBytes(temporary, _data);
            if (exists) File.Replace(temporary, target, destinationBackupFileName: null);
            else File.Move(temporary, target);
            committed = true;
        }
        finally
        {
            if (!committed && File.Exists(temporary)) File.Delete(temporary);
        }
        IsDirty = false;
    }

    /// <summary>
    /// Zapisuje plik PRG (dwa pierwsze bajty = adres ładowania) oraz wpis w katalogu.
    /// <paramref name="replace"/> nadpisuje istniejący plik (jak SAVE"@0:...").
    /// </summary>
    public Entry WriteFile(string name, ReadOnlySpan<byte> prg, bool replace = false) => WriteFile(name, prg, FileType.Prg, replace);

    /// <summary>Zapisuje bajty pliku CBM. PRG zawiera adres ładowania; SEQ i USR są dowolnymi strumieniami.</summary>
    public Entry WriteFile(string name, ReadOnlySpan<byte> data, FileType type, bool replace = false) =>
        WriteFile(PetsciiName(name), data, type, replace);

    /// <summary>Jak wyżej, ale nazwa (1-16 bajtów PETSCII, bez $A0) trafia do katalogu bez żadnych zmian.</summary>
    public Entry WriteFile(ReadOnlySpan<byte> name, ReadOnlySpan<byte> data, FileType type, bool replace = false)
    {
        if (type is not (FileType.Prg or FileType.Seq or FileType.Usr or FileType.Rel)) throw new ArgumentOutOfRangeException(nameof(type));
        if (type == FileType.Prg && data.Length < 2) throw new InvalidDataException("Plik PRG musi mieć co najmniej 2 bajty adresu ładowania.");
        if (name.Length is 0 or > 16 || name.Contains((byte)0xA0)) throw new ArgumentException("Nazwa pliku ma mieć od 1 do 16 bajtów, bez $A0.", nameof(name));
        var petscii = name.ToArray();
        var blocks = Math.Max(1, (data.Length + 253) / 254);
        var existing = FindDirectoryEntry(petscii);
        if (existing is not null && !replace) throw new IOException($"Plik \"{Encoding.ASCII.GetString(petscii)}\" już istnieje.");
        // Everything is planned before the image changes, so a failed write leaves every byte as it was. The blocks of the file
        // being replaced count as free, taken from its real chain rather than from the block count in its directory entry.
        var reclaimed = existing is null ? new HashSet<(int Track, int Sector)>() : ChainSectors(existing);
        var sectors = PlanBlocks(blocks, reclaimed) ?? throw new IOException("Brak wolnych bloków na dyskietce (DISK FULL).");
        if (existing is null && !HasDirectorySpace()) throw new IOException("Katalog dyskietki jest pełny (DIRECTORY FULL).");
        if (existing is not null) DeleteFile(existing);
        foreach (var (track, sector) in sectors) MarkAllocated(track, sector);
        WriteChain(sectors, data);
        AddDirectoryEntry(petscii, sectors[0], blocks, type);
        IsDirty = true;
        return new Entry(petscii, blocks, sectors[0].Track, sectors[0].Sector, type);
    }

    /// <summary>Kasuje plik i zwalnia jego sektory; wpis w katalogu zostaje jako skasowany.</summary>
    public void DeleteFile(string name) => DeleteFile(FindDirectoryEntry(PetsciiName(name)) ?? throw new FileNotFoundException($"Nie ma pliku \"{name}\"."));

    private void DeleteFile(Entry entry)
    {
        var track = entry.Track;
        var sector = entry.Sector;
        for (var guard = 0; track != 0 && guard < 800; guard++)
        {
            var data = Sector(track, sector);
            var nextTrack = data[0];
            var nextSector = data[1];
            if (!IsFree(track, sector)) MarkFree(track, sector);
            (track, sector) = (nextTrack, nextSector);
        }

        if (TryFindEntrySlot(entry, out var dirTrack, out var dirSector, out var offset))
        {
            var slot = Sector(dirTrack, dirSector).Slice(offset, 32);
            var linkTrack = slot[0];
            var linkSector = slot[1];
            slot.Clear();
            if (offset == 0) { slot[0] = linkTrack; slot[1] = linkSector; }
        }
        IsDirty = true;
    }

    private Entry? FindDirectoryEntry(ReadOnlySpan<byte> name)
    {
        foreach (var entry in DirectoryEntries()) if (name.SequenceEqual(entry.Name)) return entry;
        return null;
    }

    private bool TryFindEntrySlot(Entry entry, out int track, out int sector, out int offset)
    {
        track = DirectoryTrack;
        sector = 1;
        for (var guard = 0; track != 0 && guard < 64; guard++)
        {
            var data = Sector(track, sector);
            for (var slot = 0; slot < 8; slot++)
            {
                var candidate = data.Slice(slot * 32, 32);
                if ((candidate[2] & 0x80) != 0 && (candidate[2] & 0x07) == (byte)entry.Type && candidate[3] == entry.Track && candidate[4] == entry.Sector
                    && candidate[5..21].ToArray().TakeWhile(static b => b != 0xA0).SequenceEqual(entry.Name))
                {
                    offset = slot * 32;
                    return true;
                }
            }
            var nextTrack = data[0];
            var nextSector = data[1];
            (track, sector) = (nextTrack, nextSector);
        }
        offset = 0;
        return false;
    }

    /// <summary>The first free data blocks in disk order, counting <paramref name="reclaimed"/> as free; null when there are too few. Changes nothing.</summary>
    private List<(int Track, int Sector)>? PlanBlocks(int count, HashSet<(int Track, int Sector)> reclaimed)
    {
        var result = new List<(int Track, int Sector)>(count);
        for (var track = 1; track <= BamTracks; track++)
        {
            if (track == DirectoryTrack) continue;
            for (var sector = 0; sector < SectorsIn(track); sector++)
            {
                if (!IsFree(track, sector) && !reclaimed.Contains((track, sector))) continue;
                result.Add((track, sector));
                if (result.Count == count) return result;
            }
        }
        return null;
    }

    /// <summary>The sectors of a file's chain, followed through the links (a loop ends the walk). Changes nothing.</summary>
    private HashSet<(int Track, int Sector)> ChainSectors(Entry entry)
    {
        var chain = new HashSet<(int Track, int Sector)>();
        int track = entry.Track, sector = entry.Sector;
        while (track != 0 && chain.Add((track, sector)))
        {
            var data = Sector(track, sector);
            (track, sector) = (data[0], data[1]);
        }
        return chain;
    }

    /// <summary>True when a new directory entry fits: a free slot, or a free directory sector that ExtendDirectory can link in.</summary>
    private bool HasDirectorySpace() =>
        TryFindFreeDirectorySlot(out _, out _, out _) || Enumerable.Range(0, SectorsIn(DirectoryTrack)).Any(sector => IsFree(DirectoryTrack, sector));

    private void WriteChain(List<(int Track, int Sector)> sectors, ReadOnlySpan<byte> dataBytes)
    {
        for (var i = 0; i < sectors.Count; i++)
        {
            var data = Sector(sectors[i].Track, sectors[i].Sector);
            data.Clear();
            var chunk = dataBytes.Slice(i * 254, Math.Min(254, dataBytes.Length - (i * 254)));
            chunk.CopyTo(data[2..]);
            if (i + 1 < sectors.Count) { data[0] = (byte)sectors[i + 1].Track; data[1] = (byte)sectors[i + 1].Sector; }
            else { data[0] = 0; data[1] = (byte)(chunk.Length + 1); }
        }
    }

    private void AddDirectoryEntry(ReadOnlySpan<byte> name, (int Track, int Sector) first, int blocks, FileType type)
    {
        if (!TryFindFreeDirectorySlot(out var dirTrack, out var dirSector, out var offset))
            (dirTrack, dirSector, offset) = ExtendDirectory();

        var entry = Sector(dirTrack, dirSector).Slice(offset, 32);
        var linkTrack = entry[0];
        var linkSector = entry[1];
        entry.Clear();
        if (offset == 0) { entry[0] = linkTrack; entry[1] = linkSector; }
        entry[2] = (byte)(0x80 | (byte)type);
        entry[3] = (byte)first.Track;
        entry[4] = (byte)first.Sector;
        entry[5..21].Fill(0xA0);
        name.CopyTo(entry[5..]);
        entry[30] = (byte)blocks;
        entry[31] = (byte)(blocks >> 8);
    }

    private bool TryFindFreeDirectorySlot(out int track, out int sector, out int offset)
    {
        track = DirectoryTrack;
        sector = 1;
        for (var guard = 0; track != 0 && guard < 64; guard++)
        {
            var data = Sector(track, sector);
            for (var slot = 0; slot < 8; slot++)
            {
                if (data[(slot * 32) + 2] == 0)
                {
                    offset = slot * 32;
                    return true;
                }
            }
            var nextTrack = data[0];
            var nextSector = data[1];
            (track, sector) = (nextTrack, nextSector);
        }
        offset = 0;
        return false;
    }

    private (int Track, int Sector, int Offset) ExtendDirectory()
    {
        var lastTrack = DirectoryTrack;
        var lastSector = 1;
        for (var guard = 0; guard < 64; guard++)
        {
            var data = Sector(lastTrack, lastSector);
            if (data[0] == 0) break;
            (lastTrack, lastSector) = (data[0], data[1]);
        }

        for (var sector = 0; sector < SectorsIn(DirectoryTrack); sector++)
        {
            if (!IsFree(DirectoryTrack, sector)) continue;
            MarkAllocated(DirectoryTrack, sector);
            var last = Sector(lastTrack, lastSector);
            last[0] = DirectoryTrack;
            last[1] = (byte)sector;
            var created = Sector(DirectoryTrack, sector);
            created.Clear();
            created[0] = 0;
            created[1] = 0xFF;
            return (DirectoryTrack, sector, 0);
        }

        throw new IOException("Katalog dyskietki jest pełny (DIRECTORY FULL).");
    }

    private bool IsFree(int track, int sector)
    {
        if (track > BamTracks) return false;
        var bam = Sector(DirectoryTrack, 0);
        var value = bam[(track * 4) + 1 + (sector >> 3)];
        return (value & (1 << (sector & 7))) != 0;
    }

    private void MarkAllocated(int track, int sector)
    {
        if (track > BamTracks) return;
        var bam = Sector(DirectoryTrack, 0);
        var index = (track * 4) + 1 + (sector >> 3);
        bam[index] &= (byte)~(1 << (sector & 7));
        if (bam[track * 4] > 0) bam[track * 4]--;
    }

    private void MarkFree(int track, int sector)
    {
        if (track > BamTracks) return;
        var bam = Sector(DirectoryTrack, 0);
        var index = (track * 4) + 1 + (sector >> 3);
        bam[index] |= (byte)(1 << (sector & 7));
        bam[track * 4] = (byte)Math.Min(bam[track * 4] + 1, SectorsIn(track));
    }

    private static void SetBamBit(Span<byte> bam, int track, int sector, bool free)
    {
        var index = (track * 4) + 1 + (sector >> 3);
        if (free) bam[index] |= (byte)(1 << (sector & 7));
        else bam[index] &= (byte)~(1 << (sector & 7));
    }

    /// <summary>Zmienia nazwę pliku (CBM DOS <c>R:NOWA=STARA</c>). False, gdy nie ma pliku źródłowego.</summary>
    /// <exception cref="IOException">Plik o nowej nazwie już istnieje.</exception>
    public bool RenameFile(string oldName, string newName)
    {
        var target = PetsciiName(newName);
        if (target.Length == 0) throw new ArgumentException("Nazwa pliku jest pusta.", nameof(newName));
        if (FindDirectoryEntry(target) is not null) throw new IOException($"Plik \"{newName}\" już istnieje.");
        if (FindDirectoryEntry(PetsciiName(oldName)) is not { } entry || !TryFindEntrySlot(entry, out var track, out var sector, out var offset)) return false;
        var name = Sector(track, sector).Slice(offset + 5, 16);
        name.Fill(0xA0);
        target.CopyTo(name);
        IsDirty = true;
        return true;
    }

    /// <summary>Przelicza BAM od nowa z łańcuchów katalogu i plików (CBM DOS <c>V</c>).</summary>
    public void Validate()
    {
        var bam = Sector(DirectoryTrack, 0);
        for (var track = 1; track <= BamTracks; track++)
        {
            bam.Slice(track * 4, 4).Clear();
            for (var sector = 0; sector < SectorsIn(track); sector++) SetBamBit(bam, track, sector, true);
            bam[track * 4] = (byte)SectorsIn(track);
        }
        MarkAllocated(DirectoryTrack, 0);
        MarkChain(DirectoryTrack, 1);
        foreach (var entry in DirectoryEntries())
        {
            MarkChain(entry.Track, entry.Sector);
            if (entry.SideSectorTrack != 0) MarkChain(entry.SideSectorTrack, entry.SideSector);
        }
        IsDirty = true;
    }

    // Sektor już zajęty kończy łańcuch, więc pętla w uszkodzonym obrazie nie zawiesza Validate.
    private void MarkChain(int track, int sector)
    {
        var visited = new HashSet<(int Track, int Sector)>(); // tracks above the BAM have no "allocated" bit to end a loop
        while (track != 0 && visited.Add((track, sector)))
        {
            var data = Sector(track, sector); // first: a link outside the image throws InvalidDataException
            if (track <= BamTracks)
            {
                if (!IsFree(track, sector)) return;
                MarkAllocated(track, sector);
            }
            (track, sector) = (data[0], data[1]);
        }
    }

    /// <summary>Katalog jako program BASIC (ładowany pod $0401), tak jak LOAD"$",8.</summary>
    public byte[] DirectoryListing(int loadAddress = 0x0401)
    {
        var header = Sector(DirectoryTrack, 0);
        byte[] id = [header[0xA2], header[0xA3], 0x20, header[0xA5], header[0xA6]];
        return BuildDirectoryListing(header.Slice(0x90, 16), id, DirectoryEntries(), FreeBlocks(), loadAddress);
    }

    /// <summary>Listing katalogu dowolnego obrazu CBM: nazwa dyskietki (16 B), identyfikator z typem DOS, pliki i wolne bloki.</summary>
    public static byte[] BuildDirectoryListing(ReadOnlySpan<byte> diskName, ReadOnlySpan<byte> idAndDosType, IEnumerable<Entry> entries, int freeBlocks, int loadAddress = 0x0401)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var program = new List<byte> { (byte)loadAddress, (byte)(loadAddress >> 8) };
        void Line(int number, byte[] text)
        {
            var next = loadAddress + program.Count - 2 + 5 + text.Length;
            program.AddRange([(byte)next, (byte)(next >> 8), (byte)number, (byte)(number >> 8)]);
            program.AddRange(text);
            program.Add(0);
        }
        var title = new List<byte> { 0x12, (byte)'"' };
        title.AddRange(diskName.ToArray().Select(static b => b == 0xA0 ? (byte)0x20 : b));
        title.AddRange([(byte)'"', 0x20]);
        title.AddRange(idAndDosType.ToArray());
        Line(0, [.. title]);
        foreach (var entry in entries)
        {
            var text = new List<byte>(Encoding.ASCII.GetBytes(new string(' ', entry.Blocks < 10 ? 3 : entry.Blocks < 100 ? 2 : entry.Blocks < 1000 ? 1 : 0)));
            text.Add((byte)'"');
            text.AddRange(entry.Name);
            text.Add((byte)'"');
            var type = entry.Type switch { FileType.Seq => "SEQ", FileType.Usr => "USR", FileType.Rel => "REL", _ => "PRG" };
            text.AddRange(Encoding.ASCII.GetBytes(new string(' ', Math.Max(0, 16 - entry.Name.Length)) + " " + type));
            Line(entry.Blocks, [.. text]);
        }
        Line(freeBlocks, Encoding.ASCII.GetBytes("BLOCKS FREE.             "));
        program.AddRange([0, 0]);
        return [.. program];
    }
}
