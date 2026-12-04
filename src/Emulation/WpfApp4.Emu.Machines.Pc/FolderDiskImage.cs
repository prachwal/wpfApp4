using System.Text;
using WpfApp4.Emu.Abstractions;
using Microsoft.Win32.SafeHandles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// A host folder shown to the guest as an MBR-partitioned FAT16 hard disk (T17.13, rewritten for wpfApp4). Read only, or writable: guest writes are kept in memory and written back to the host files by <see cref="Flush"/> (FolderDiskImage.Write.cs).
/// The layout (MBR, boot sector, FATs, root directory, subdirectories) is built once in memory; file data is read from the host
/// files on demand, so a large file costs no memory. Files and folders become 8.3 names (upper case, <c>~N</c> on a clash, no
/// long names), links are not followed, and the size is one of the geometries of the AT BIOS table (<see cref="AtFixedDiskTypes"/>),
/// so drive D: of the AT can name it in CMOS.
/// <para>
/// ponytail: longest content ~84 MB (the biggest BIOS table type holds 112 MB and the content may fill three quarters of it), at
/// most 2048 entries, at most 512 in the root; add FAT32 or the user type table when that is not enough.
/// </para>
/// </summary>
public sealed partial class FolderDiskImage : IHardDiskImage
{
    public const int SectorSize = RawHardDiskImage.SectorSize;
    public const int SectorsPerTrackFixed = 17;
    public const int MaxEntries = 2048;
    public const int MaxDepth = 8;
    private const int RootEntries = 512;
    private const int RootSectors = RootEntries * 32 / SectorSize;
    private const int PartitionStart = SectorsPerTrackFixed;

    /// <summary>Folder (at the top of the shared folder) that takes what the guest deletes; it is never shown to the guest.</summary>
    public const string DeletedFolderName = ".deleted";
    private const string TempSuffix = ".wpfapp4.tmp";

    private static readonly int[] ClusterSizes = [1, 2, 4, 8, 16, 32];

    private readonly byte[] _meta;
    private readonly int _metaSectors;
    private readonly long _dataStart;
    private readonly int _sectorsPerCluster;
    private readonly Extent[] _extents;
    private readonly object _gate = new();
    private readonly object _flushGate = new();
    private readonly Dictionary<long, byte[]> _overlay = [];
    private readonly Dictionary<string, Known> _known;
    private readonly string _rootFull;
    private readonly bool _writable;
    private readonly int _fatSectors;
    private HashSet<long> _dirty = [];
    private long _lastWriteTick;
    private bool _disposed;
    private SafeFileHandle? _handle;
    private int _handleExtent = -1;
    private string? _handlePath;

    private FolderDiskImage(string folder, byte[] meta, int metaSectors, long dataStart, int sectorsPerCluster, Extent[] extents, int cylinders, int heads, byte fixedDiskType, bool writable, int fatSectors, Dictionary<string, Known> known)
    {
        Folder = folder;
        _rootFull = folder;
        _writable = writable;
        _fatSectors = fatSectors;
        _known = known;
        _meta = meta;
        _metaSectors = metaSectors;
        _dataStart = dataStart;
        _sectorsPerCluster = sectorsPerCluster;
        _extents = extents;
        Cylinders = cylinders;
        Heads = heads;
        FixedDiskType = fixedDiskType;
    }

    /// <summary>The host folder behind the image.</summary>
    public string Folder { get; }

    public int Cylinders { get; }

    public int Heads { get; }

    public int SectorsPerTrack => SectorsPerTrackFixed;

    public long TotalSectors => (long)Cylinders * Heads * SectorsPerTrackFixed;

    public bool IsWritable => _writable;

    /// <summary>Type 1..14 of the AT BIOS table whose geometry the image has (CMOS 12h).</summary>
    public byte FixedDiskType { get; }

    /// <summary>Number of files and folders shown (without the root).</summary>
    public int EntryCount { get; private init; }

    private readonly record struct Extent(int FirstCluster, int Count, FileRef File, long Length);

    /// <summary>A host file behind a run of clusters; its path moves when a flush renames or deletes the file.</summary>
    private sealed class FileRef(string path)
    {
        public string Path { get; set; } = path;
    }

    /// <summary>What the host folder holds for one guest entry (key: short-name path such as <c>DOCS/A.TXT</c>).</summary>
    private sealed class Known
    {
        public required string HostPath { get; set; }
        public required bool IsDirectory { get; init; }
        public long Size { get; set; }
        public int FirstCluster { get; set; }
        public MediaFileVersion? Version { get; set; }
        public FileRef? Ref { get; set; }
    }

    private sealed class Node(string path, string shortName, bool isDirectory, long length, DateTime time, bool readOnly)
    {
        public string Path { get; } = path;
        public string ShortName { get; } = shortName;
        public bool IsDirectory { get; } = isDirectory;
        public long Length { get; } = length;
        public DateTime Time { get; } = time;
        public bool ReadOnly { get; } = readOnly;
        public List<Node> Children { get; } = [];
        public Node? Parent { get; set; }
        public int FirstCluster { get; set; }
        public int ClusterCount { get; set; }
        public FileRef? Ref { get; set; }
    }

    /// <summary>Builds the image of <paramref name="folder"/> (a full path the caller already checked with <see cref="HostFolderPolicy"/>).</summary>
    /// <exception cref="HostFolderException">The folder is missing, too big or has too many entries.</exception>
    public static FolderDiskImage Build(string folder, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(full))
        {
            throw new HostFolderException("The folder does not exist.");
        }

        int count = 0;
        Node root = new(full, string.Empty, true, 0, DateTime.Now, false);
        try
        {
            Scan(root, 0, ref count);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException)
        {
            throw new HostFolderException("The folder cannot be read.", ex);
        }

        if (root.Children.Count > RootEntries)
        {
            throw new HostFolderException($"The folder has more than {RootEntries} entries in its top level.");
        }

        foreach ((byte type, int cylinders, int heads) in AtFixedDiskTypes.Table.OrderBy(t => (long)t.Cylinders * t.Heads))
        {
            long total = (long)cylinders * heads * SectorsPerTrackFixed;
            long partition = total - PartitionStart;
            foreach (int spc in ClusterSizes)
            {
                (int clusters, int fat) = Fit(partition, spc);
                if (clusters is < 4085 or > 65524)
                {
                    continue;
                }

                NeededClusters(root, spc, out int dirClusters, out int fileClusters);
                if ((long)(dirClusters + fileClusters) * 4 <= (long)clusters * 3)
                {
                    return Layout(full, root, count, cylinders, heads, type, spc, fat, clusters, dirClusters, writable);
                }
            }
        }

        throw new HostFolderException("The folder is too big for the disk.");
    }

    private static void Scan(Node directory, int depth, ref int count)
    {
        if (depth >= MaxDepth)
        {
            return;
        }

        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (FileSystemInfo info in new DirectoryInfo(directory.Path).EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.Ordinal))
        {
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || (directory.Parent is null && info.Name == DeletedFolderName) || info.Name.EndsWith(TempSuffix, StringComparison.Ordinal))
            {
                continue; // links are never followed: the target may be outside the folder
            }

            bool isDirectory = info is DirectoryInfo;
            long length = isDirectory ? 0 : ((FileInfo)info).Length;
            if (length > int.MaxValue)
            {
                throw new HostFolderException($"'{info.Name}' is too big.");
            }

            if (++count > MaxEntries)
            {
                throw new HostFolderException($"The folder has more than {MaxEntries} files and folders.");
            }

            Node node = new(info.FullName, ShortName(info.Name, isDirectory, used), isDirectory, length, info.LastWriteTime, info.Attributes.HasFlag(FileAttributes.ReadOnly)) { Parent = directory };
            directory.Children.Add(node);
            if (isDirectory)
            {
                Scan(node, depth + 1, ref count);
            }
        }
    }

    private static (int Clusters, int FatSectors) Fit(long partitionSectors, int sectorsPerCluster)
    {
        int fat = 1;
        for (int i = 0; i < 4; i++)
        {
            long clusters = (partitionSectors - 1 - RootSectors - (2L * fat)) / sectorsPerCluster;
            fat = (int)((((clusters + 2) * 2) + SectorSize - 1) / SectorSize);
        }

        long final = (partitionSectors - 1 - RootSectors - (2L * fat)) / sectorsPerCluster;
        return (final > 100000 ? 100000 : (int)final, fat);
    }

    private static void NeededClusters(Node root, int spc, out int dirClusters, out int fileClusters)
    {
        int clusterBytes = spc * SectorSize;
        dirClusters = 0;
        fileClusters = 0;
        Stack<Node> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Node directory = pending.Pop();
            if (directory != root)
            {
                dirClusters += Math.Max(1, ((directory.Children.Count + 2) * 32 + clusterBytes - 1) / clusterBytes);
            }

            foreach (Node child in directory.Children)
            {
                if (child.IsDirectory)
                {
                    pending.Push(child);
                }
                else
                {
                    fileClusters += (int)((child.Length + clusterBytes - 1) / clusterBytes);
                }
            }
        }

    }

    private static FolderDiskImage Layout(string folder, Node root, int count, int cylinders, int heads, byte type, int spc, int fatSectors, int clusters, int dirClusters, bool writable)
    {
        int clusterBytes = spc * SectorSize;
        long total = (long)cylinders * heads * SectorsPerTrackFixed;
        int partition = (int)(total - PartitionStart);
        long dataStart = PartitionStart + 1 + (2L * fatSectors) + RootSectors;
        int metaSectors = (int)(dataStart + ((long)dirClusters * spc));
        byte[] meta = new byte[metaSectors * SectorSize];

        // Directories first (contiguous), then files; every chain is one run.
        int next = 2;
        List<Node> directories = [root];
        for (int i = 0; i < directories.Count; i++)
        {
            Node directory = directories[i];
            if (directory != root)
            {
                directory.ClusterCount = Math.Max(1, ((directory.Children.Count + 2) * 32 + clusterBytes - 1) / clusterBytes);
                directory.FirstCluster = next;
                next += directory.ClusterCount;
            }

            directories.AddRange(directory.Children.Where(c => c.IsDirectory));
        }

        List<Extent> extents = [];
        foreach (Node directory in directories)
        {
            foreach (Node file in directory.Children.Where(c => !c.IsDirectory))
            {
                if (file.Length == 0)
                {
                    continue;
                }

                file.ClusterCount = (int)((file.Length + clusterBytes - 1) / clusterBytes);
                file.FirstCluster = next;
                file.Ref = new FileRef(file.Path);
                extents.Add(new Extent(next, file.ClusterCount, file.Ref, file.Length));
                next += file.ClusterCount;
            }
        }

        // FAT (two copies).
        int fatOffset = (PartitionStart + 1) * SectorSize;
        Span<byte> fat = meta.AsSpan(fatOffset, fatSectors * SectorSize);
        WriteWord(fat, 0, 0xFFF8);
        WriteWord(fat, 1, 0xFFFF);
        foreach (Node node in directories.Where(d => d != root).Concat(directories.SelectMany(d => d.Children).Where(c => !c.IsDirectory && c.ClusterCount > 0)))
        {
            for (int c = 0; c < node.ClusterCount; c++)
            {
                WriteWord(fat, node.FirstCluster + c, c == node.ClusterCount - 1 ? 0xFFFF : node.FirstCluster + c + 1);
            }
        }

        fat.CopyTo(meta.AsSpan(fatOffset + (fatSectors * SectorSize), fatSectors * SectorSize));

        // Directories: the root has its fixed area, the others their clusters at the start of the data area.
        foreach (Node directory in directories)
        {
            Span<byte> area = directory == root
                ? meta.AsSpan((int)(dataStart - RootSectors) * SectorSize, RootSectors * SectorSize)
                : meta.AsSpan((int)(dataStart + ((long)(directory.FirstCluster - 2) * spc)) * SectorSize, directory.ClusterCount * clusterBytes);
            int slot = 0;
            if (directory != root)
            {
                WriteEntry(area, slot++, ". "u8, 0x10, directory.Time, directory.FirstCluster, 0);
                WriteEntry(area, slot++, ".."u8, 0x10, directory.Time, directory.Parent == root ? 0 : directory.Parent!.FirstCluster, 0);
            }

            foreach (Node child in directory.Children)
            {
                byte attributes = (byte)(child.IsDirectory ? 0x10 : 0x20 | (child.ReadOnly ? 0x01 : 0));
                WriteEntry(area, slot++, Encoding.ASCII.GetBytes(child.ShortName), attributes, child.Time, child.FirstCluster, (int)child.Length);
            }
        }

        WriteMbr(meta, total, heads, partition, partition < 65536 ? (byte)0x04 : (byte)0x06);
        WriteBootSector(meta.AsSpan(PartitionStart * SectorSize, SectorSize), spc, fatSectors, partition, heads);

        Dictionary<string, Known> known = new(StringComparer.OrdinalIgnoreCase);
        if (writable)
        {
            foreach (Node directory in directories)
            {
                string prefix = directory == root ? string.Empty : GuestPath(directory) + "/";
                foreach (Node child in directory.Children)
                {
                    Known entry = new() { HostPath = child.Path, IsDirectory = child.IsDirectory, Size = child.Length, FirstCluster = child.FirstCluster, Ref = child.Ref };
                    if (!child.IsDirectory)
                    {
                        try
                        {
                            entry.Version = MediaFileVersion.Of(child.Path);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            entry.Version = null; // unreadable now: the first write goes beside it as a conflict copy
                        }
                    }

                    known[prefix + ShortNameText(child.ShortName)] = entry;
                }
            }
        }

        return new FolderDiskImage(folder, meta, metaSectors, dataStart, spc, [.. extents], cylinders, heads, type, writable, fatSectors, known) { EntryCount = count };
    }

    private static string GuestPath(Node node) => node.Parent is null || node.Parent.Parent is null
        ? ShortNameText(node.ShortName)
        : GuestPath(node.Parent) + "/" + ShortNameText(node.ShortName);

    /// <summary>"README  TXT" (8+3 padded) to "README.TXT".</summary>
    private static string ShortNameText(string padded)
    {
        string name = padded[..8].TrimEnd();
        string extension = padded.Length > 8 ? padded[8..].TrimEnd() : string.Empty;
        return extension.Length > 0 ? name + "." + extension : name;
    }

    private static void WriteWord(Span<byte> table, int index, int value)
    {
        table[index * 2] = (byte)value;
        table[(index * 2) + 1] = (byte)(value >> 8);
    }

    private static void Put16(Span<byte> target, int offset, int value)
    {
        target[offset] = (byte)value;
        target[offset + 1] = (byte)(value >> 8);
    }

    private static void WriteEntry(Span<byte> area, int slot, ReadOnlySpan<byte> name, byte attributes, DateTime time, int cluster, int size)
    {
        Span<byte> entry = area.Slice(slot * 32, 32);
        entry.Fill(0x20);
        name.CopyTo(entry);
        if (name.Length < 11)
        {
            entry[name.Length..11].Fill(0x20);
        }

        entry[11] = attributes;
        entry[12..32].Clear();
        DateTime t = time.Year is < 1980 or > 2107 ? new DateTime(1980, 1, 1) : time;
        int dosTime = (t.Hour << 11) | (t.Minute << 5) | (t.Second / 2);
        int dosDate = ((t.Year - 1980) << 9) | (t.Month << 5) | t.Day;
        entry[22] = (byte)dosTime; entry[23] = (byte)(dosTime >> 8);
        entry[24] = (byte)dosDate; entry[25] = (byte)(dosDate >> 8);
        entry[26] = (byte)cluster; entry[27] = (byte)(cluster >> 8);
        entry[28] = (byte)size; entry[29] = (byte)(size >> 8); entry[30] = (byte)(size >> 16); entry[31] = (byte)(size >> 24);
    }

    private static void WriteMbr(byte[] meta, long total, int heads, int partition, byte type)
    {
        Span<byte> mbr = meta.AsSpan(0, SectorSize);
        Span<byte> entry = mbr.Slice(0x1BE, 16);
        entry[0] = 0x00;
        (entry[1], entry[2], entry[3]) = Chs(PartitionStart, heads);
        entry[4] = type;
        (entry[5], entry[6], entry[7]) = Chs(total - 1, heads);
        BitConverter.TryWriteBytes(entry[8..12], PartitionStart);
        BitConverter.TryWriteBytes(entry[12..16], partition);
        mbr[510] = 0x55;
        mbr[511] = 0xAA;
    }

    private static (byte Head, byte SectorCylinderHigh, byte CylinderLow) Chs(long lba, int heads)
    {
        long cylinder = Math.Min(1023, lba / ((long)heads * SectorsPerTrackFixed));
        int head = (int)(lba / SectorsPerTrackFixed % heads);
        int sector = (int)(lba % SectorsPerTrackFixed) + 1;
        return ((byte)head, (byte)(sector | (int)((cylinder >> 2) & 0xC0)), (byte)cylinder);
    }

    private static void WriteBootSector(Span<byte> boot, int spc, int fatSectors, int partition, int heads)
    {
        boot[0] = 0xEB; boot[1] = 0x3C; boot[2] = 0x90;
        "MSDOS5.0"u8.CopyTo(boot[3..]);
        Put16(boot, 11, SectorSize);
        boot[13] = (byte)spc;
        Put16(boot, 14, 1);
        boot[16] = 2;
        Put16(boot, 17, RootEntries);
        Put16(boot, 19, partition < 65536 ? partition : 0);
        boot[21] = 0xF8;
        Put16(boot, 22, fatSectors);
        Put16(boot, 24, SectorsPerTrackFixed);
        Put16(boot, 26, heads);
        BitConverter.TryWriteBytes(boot[28..32], PartitionStart);
        BitConverter.TryWriteBytes(boot[32..36], partition < 65536 ? 0 : partition);
        boot[36] = 0x80;
        boot[38] = 0x29;
        BitConverter.TryWriteBytes(boot[39..43], 0x48464C44);
        "HOSTFOLDER "u8.CopyTo(boot[43..]);
        "FAT16   "u8.CopyTo(boot[54..]);
        boot[62] = 0xFA; boot[63] = 0xF4;           // CLI; HLT: the disk has no system
        boot[510] = 0x55; boot[511] = 0xAA;
    }

    private static string ShortName(string name, bool isDirectory, HashSet<string> used)
    {
        int dot = isDirectory ? -1 : name.LastIndexOf('.');
        string baseName = Clean(dot > 0 ? name[..dot] : dot == 0 ? name[1..] : name);
        string extension = dot >= 0 ? Clean(name[(dot + 1)..]) : string.Empty;
        if (baseName.Length == 0)
        {
            baseName = "_";
        }

        extension = extension.Length > 3 ? extension[..3] : extension;
        string candidate = Combine(baseName.Length > 8 ? baseName[..8] : baseName, extension);
        for (int n = 1; !used.Add(candidate); n++)
        {
            string suffix = "~" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            candidate = Combine(baseName[..Math.Min(baseName.Length, 8 - suffix.Length)] + suffix, extension);
        }

        return candidate;
    }

    private static string Combine(string baseName, string extension) => baseName.PadRight(8) + extension.PadRight(3);

    private static string Clean(string text)
    {
        StringBuilder result = new(text.Length);
        foreach (char c in text)
        {
            if (c is ' ' or '.')
            {
                continue;
            }

            char u = char.ToUpperInvariant(c);
            result.Append(u is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '$' or '%' or '\'' or '-' or '_' or '@' or '~' or '`' or '!' or '(' or ')' or '{' or '}' or '^' or '#' or '&' ? u : '_');
        }

        return result.ToString();
    }

    public void ReadSector(long lba, Span<byte> destination)
    {
        if ((ulong)lba >= (ulong)TotalSectors)
        {
            throw new ArgumentOutOfRangeException(nameof(lba));
        }

        lock (_gate)
        {
            if (_overlay.TryGetValue(lba, out byte[]? written))
            {
                written.CopyTo(destination);
                return;
            }

            ReadBaseLocked(lba, destination[..SectorSize]);
        }
    }

    /// <summary>The sector as built from the host (no guest writes); the caller holds <c>_gate</c>.</summary>
    private void ReadBaseLocked(long lba, Span<byte> sector)
    {
        if (lba < _metaSectors)
        {
            _meta.AsSpan((int)lba * SectorSize, SectorSize).CopyTo(sector);
            return;
        }

        sector.Clear();
        long relative = lba - _dataStart;
        int cluster = (int)(relative / _sectorsPerCluster) + 2;
        int index = FindExtent(cluster);
        if (index < 0)
        {
            return;
        }

        Extent extent = _extents[index];
        long offset = (relative - ((long)(extent.FirstCluster - 2) * _sectorsPerCluster)) * SectorSize;
        long want = Math.Min(SectorSize, extent.Length - offset);
        if (want <= 0)
        {
            return;
        }

        try
        {
            string path = extent.File.Path;
            if (_handleExtent != index || _handlePath != path)
            {
                _handle?.Dispose();
                _handle = null;
                _handleExtent = -1;
                _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _handleExtent = index;
                _handlePath = path;
            }

            _ = RandomAccess.Read(_handle!, sector[..(int)want], offset);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            sector.Clear(); // the file changed on the host: the guest sees zeros, never an error that aborts the machine
            _handle?.Dispose();
            _handle = null;
            _handleExtent = -1;
        }
    }

    private int FindExtent(int cluster)
    {
        int low = 0;
        int high = _extents.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            Extent extent = _extents[middle];
            if (cluster < extent.FirstCluster)
            {
                high = middle - 1;
            }
            else if (cluster >= extent.FirstCluster + extent.Count)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }

    public void WriteSector(long lba, ReadOnlySpan<byte> source)
    {
        if (!_writable)
        {
            throw new InvalidOperationException("The folder disk is read only.");
        }

        if ((ulong)lba >= (ulong)TotalSectors)
        {
            throw new ArgumentOutOfRangeException(nameof(lba));
        }

        // The array is never changed once stored (a flush reads a copy of the table), so a rewrite swaps it.
        byte[] copy = source[..SectorSize].ToArray();
        lock (_gate)
        {
            _overlay[lba] = copy;
            _ = _dirty.Add(lba);
            _lastWriteTick = Environment.TickCount64;
        }
    }

    /// <summary>Writes pending guest changes back to the host (see <see cref="Flush"/>), then closes the image.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_writable)
        {
            _ = Flush(force: true);
        }

        lock (_gate)
        {
            _disposed = true;
            _handle?.Dispose();
            _handle = null;
        }
    }
}
