using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>What one <see cref="FolderDiskImage.Flush"/> did to the host folder.</summary>
/// <param name="Changes">Files and folders written, created, renamed or moved to <c>.deleted</c>.</param>
/// <param name="Errors">What could not be written (the changes are tried again at the next flush).</param>
/// <param name="Conflicts">Files the host changed meanwhile: (the file left alone, the copy written beside it).</param>
/// <param name="Deleted">Where deleted files and folders went (inside <c>.deleted</c>).</param>
public sealed record FolderFlushResult(int Changes, IReadOnlyList<string> Errors, IReadOnlyList<(string Original, string Written)> Conflicts, IReadOnlyList<string> Deleted)
{
    public static FolderFlushResult None { get; } = new(0, [], [], []);
}

/// <summary>
/// Write-back of guest changes (T17.13 stage B). The guest writes sectors into an in-memory overlay (never into the host). A flush
/// reads the FAT16 volume the guest left (overlay over the host-built base), compares it with what the folder held, and applies the
/// difference with the safeguards of the owner's brief:
/// <list type="bullet">
/// <item>nothing outside the shared folder: every target is checked after resolving links, and links are refused;</item>
/// <item>guest names are 8.3 and map to the existing host files (the host's long names stay, the mapping is the stable short name of stage A);</item>
/// <item>a file the host changed meanwhile is not overwritten: <see cref="MediaFileVersion.PathToWrite"/> gives a <c>.conflict-*</c> copy beside it, and
/// <see cref="MediaFileVersion.Wrote"/> tells the user;</item>
/// <item>what the guest deletes moves to <c>.deleted</c> in the shared folder, never gone for good;</item>
/// <item>the image has a fixed size, so the guest cannot grow the folder beyond the disk (a full disk is the guest's error).</item>
/// </list>
/// ponytail: the guest's long names (VFAT) are not understood, so a file it creates has its 8.3 name on the host; the overlay keeps every
/// sector the guest wrote for the life of the image (at most the disk size); dates written by the guest are not copied to host files.
/// </summary>
public sealed partial class FolderDiskImage
{
    /// <summary>A background flush waits until the guest has not written for this long (a FAT and its directory are written apart).</summary>
    public const int QuietMilliseconds = 500;

    /// <summary>Raised after a flush that changed something or failed, on the thread that flushed.</summary>
    public event Action<FolderFlushResult>? Flushed;

    /// <summary>True while guest writes wait for a flush.</summary>
    public bool HasPendingWrites
    {
        get
        {
            lock (_gate)
            {
                return _dirty.Count > 0;
            }
        }
    }

    /// <summary>
    /// Writes the guest's changes to the host folder. <paramref name="force"/> = false skips the flush while the guest is still writing.
    /// Errors do not throw: they are in the result and the changes stay pending.
    /// </summary>
    public FolderFlushResult Flush(bool force = false)
    {
        if (!_writable)
        {
            return FolderFlushResult.None;
        }

        FolderFlushResult result;
        lock (_flushGate)
        {
            Dictionary<long, byte[]> view;
            HashSet<long> dirty;
            lock (_gate)
            {
                if (_disposed || _dirty.Count == 0 || (!force && Environment.TickCount64 - _lastWriteTick < QuietMilliseconds))
                {
                    return FolderFlushResult.None;
                }

                view = new(_overlay);
                dirty = _dirty;
                _dirty = [];
            }

            result = new FlushRun(this, view, dirty).Execute();
            lock (_gate)
            {
                if (result.Errors.Count > 0)
                {
                    _dirty.UnionWith(dirty);
                }

                _handle?.Dispose(); // the host files may have been replaced
                _handle = null;
                _handleExtent = -1;
            }
        }

        if (result.Changes > 0 || result.Errors.Count > 0)
        {
            Flushed?.Invoke(result);
        }

        return result;
    }

    private readonly record struct Guest(string Path, string Parent, string HostName, bool IsDirectory, int First, long Size);

    private sealed class FlushRun(FolderDiskImage image, Dictionary<long, byte[]> view, HashSet<long> dirty)
    {
        private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        private const string Bad = "￿"; // marks a name with a byte Windows cannot hold

        private readonly List<string> _errors = [];
        private readonly List<(string Original, string Written)> _conflicts = [];
        private readonly List<string> _deleted = [];
        private readonly byte[] _sector = new byte[SectorSize];
        private byte[] _fat = [];
        private int _maxCluster;
        private int _changes;

        public FolderFlushResult Execute()
        {
            try
            {
                List<Guest> guest = Parse();
                Apply(guest);
            }
            catch (Exception ex) when (ex is HostFolderException or IOException or UnauthorizedAccessException)
            {
                _errors.Add(ex.Message);
            }

            return new(_changes, _errors, _conflicts, _deleted);
        }

        private void ReadVirtual(long lba, Span<byte> destination)
        {
            if (view.TryGetValue(lba, out byte[]? written))
            {
                written.CopyTo(destination);
                return;
            }

            lock (image._gate)
            {
                image.ReadBaseLocked(lba, destination[..SectorSize]);
            }
        }

        private List<Guest> Parse()
        {
            byte[] boot = new byte[SectorSize];
            ReadVirtual(PartitionStart, boot);
            if (boot[13] != image._sectorsPerCluster || BitConverter.ToUInt16(boot, 11) != SectorSize || BitConverter.ToUInt16(boot, 14) != 1
                || boot[16] != 2 || BitConverter.ToUInt16(boot, 17) != RootEntries || BitConverter.ToUInt16(boot, 22) != image._fatSectors
                || boot[510] != 0x55 || boot[511] != 0xAA)
            {
                throw new HostFolderException("The guest changed the disk layout; nothing was written to the folder.");
            }

            _fat = new byte[image._fatSectors * SectorSize];
            for (int i = 0; i < image._fatSectors; i++)
            {
                ReadVirtual(PartitionStart + 1 + i, _fat.AsSpan(i * SectorSize, SectorSize));
            }

            _maxCluster = Math.Min((int)((image.TotalSectors - image._dataStart) / image._sectorsPerCluster) + 1, (_fat.Length / 2) - 1);
            long rootStart = image._dataStart - RootSectors;
            byte[] root = new byte[RootSectors * SectorSize];
            for (int i = 0; i < RootSectors; i++)
            {
                ReadVirtual(rootStart + i, root.AsSpan(i * SectorSize, SectorSize));
            }

            List<Guest> result = [];
            Walk(root, string.Empty, 0, result, []);
            return result;
        }

        private List<int> Chain(int first)
        {
            List<int> clusters = [];
            int cluster = first;
            while (cluster >= 2 && cluster <= _maxCluster && clusters.Count <= _maxCluster)
            {
                clusters.Add(cluster);
                int next = BitConverter.ToUInt16(_fat, cluster * 2);
                if (next >= 0xFFF8 || next < 2)
                {
                    break;
                }

                cluster = next;
            }

            return clusters;
        }

        private byte[] ReadClusters(List<int> clusters)
        {
            int clusterBytes = image._sectorsPerCluster * SectorSize;
            byte[] bytes = new byte[clusters.Count * clusterBytes];
            for (int c = 0; c < clusters.Count; c++)
            {
                for (int s = 0; s < image._sectorsPerCluster; s++)
                {
                    ReadVirtual(image._dataStart + ((long)(clusters[c] - 2) * image._sectorsPerCluster) + s, bytes.AsSpan((c * clusterBytes) + (s * SectorSize), SectorSize));
                }
            }

            return bytes;
        }

        private void Walk(byte[] area, string parent, int depth, List<Guest> result, HashSet<int> seenDirectories)
        {
            for (int offset = 0; offset + 32 <= area.Length && area[offset] != 0; offset += 32)
            {
                byte attributes = area[offset + 11];
                if (area[offset] == 0xE5 || attributes == 0x0F || (attributes & 0x08) != 0 || area[offset] == (byte)'.')
                {
                    continue;
                }

                if (!TryName(area.AsSpan(offset, 11), out string? name))
                {
                    _errors.Add($"A name the host cannot hold was skipped: '{System.Text.Encoding.Latin1.GetString(area, offset, 11).TrimEnd()}'.");
                    continue;
                }

                if (result.Count >= MaxEntries)
                {
                    _errors.Add($"More than {MaxEntries} files and folders: the rest was skipped.");
                    return;
                }

                bool isDirectory = (attributes & 0x10) != 0;
                int first = BitConverter.ToUInt16(area, offset + 26);
                long size = isDirectory ? 0 : BitConverter.ToUInt32(area, offset + 28);
                string path = parent.Length == 0 ? name : parent + "/" + name;
                result.Add(new Guest(path, parent, name, isDirectory, first, size));
                if (isDirectory && depth < MaxDepth && first >= 2 && seenDirectories.Add(first))
                {
                    Walk(ReadClusters(Chain(first)), path, depth + 1, result, seenDirectories);
                }
            }
        }

        // A guest name must be a plain 8.3 name Windows accepts: printable ASCII, none of the forbidden characters, no device name.
        private static bool TryName(ReadOnlySpan<byte> raw, [NotNullWhen(true)] out string? name)
        {
            name = null;
            char[] invalid = Path.GetInvalidFileNameChars();
            string baseName = Decode(raw[..8], invalid);
            string extension = Decode(raw[8..], invalid);
            if (baseName.Length == 0 || baseName.Contains('.', StringComparison.Ordinal) || extension.Contains('.', StringComparison.Ordinal)
                || baseName == Bad || extension == Bad || Reserved.Contains(baseName))
            {
                return false;
            }

            name = extension.Length > 0 ? baseName + "." + extension : baseName;
            return true;

            static string Decode(ReadOnlySpan<byte> part, char[] invalidChars)
            {
                Span<char> chars = stackalloc char[part.Length];
                for (int i = 0; i < part.Length; i++)
                {
                    byte b = part[i];
                    chars[i] = b is < 0x20 or > 0x7E || invalidChars.Contains((char)b) ? Bad[0] : (char)b;
                }

                string text = new string(chars).TrimEnd(' ');
                return text.Contains(Bad[0], StringComparison.Ordinal) ? Bad : text;
            }
        }

        private void Apply(List<Guest> guest)
        {
            Dictionary<string, Known> known = image._known;
            HashSet<string> guestPaths = new(guest.Select(g => g.Path), StringComparer.OrdinalIgnoreCase);
            HashSet<string> handled = new(StringComparer.OrdinalIgnoreCase);

            // A name that is now a file where a folder was (or the reverse): the old one is a deletion.
            foreach (Guest g in guest)
            {
                if (known.TryGetValue(g.Path, out Known? old) && old.IsDirectory != g.IsDirectory)
                {
                    Try(g.Path, () => MoveToDeleted(g.Path, old));
                }
            }

            List<KeyValuePair<string, Known>> gone = [.. known.Where(k => !guestPaths.Contains(k.Key))];
            Dictionary<(int, bool), KeyValuePair<string, Known>> byCluster = [];
            foreach (KeyValuePair<string, Known> item in gone.Where(k => k.Value.FirstCluster >= 2))
            {
                _ = byCluster.TryAdd((item.Value.FirstCluster, item.Value.IsDirectory), item);
            }

            foreach (Guest g in guest)
            {
                if (known.TryGetValue(g.Path, out Known? existing))
                {
                    if (!g.IsDirectory && Changed(existing, g))
                    {
                        Try(g.Path, () => WriteFile(existing, g));
                    }

                    continue;
                }

                if (g.Parent.Length > 0 && !known.ContainsKey(g.Parent))
                {
                    continue; // its folder failed: the error is already listed
                }

                string parentHost = g.Parent.Length == 0 ? image._rootFull : known[g.Parent].HostPath;
                string destination = Path.Combine(parentHost, g.HostName);
                if (g.First >= 2 && byCluster.TryGetValue((g.First, g.IsDirectory), out KeyValuePair<string, Known> source)
                    && !handled.Contains(source.Key) && known.ContainsKey(source.Key) && IsPlainRename(source.Value, g))
                {
                    _ = handled.Add(source.Key);
                    Try(g.Path, () => Rename(source.Key, source.Value, g, destination));
                    continue;
                }

                if (known.Count >= MaxEntries)
                {
                    _errors.Add($"More than {MaxEntries} files and folders: '{g.Path}' was not created.");
                    continue;
                }

                Try(g.Path, () => Create(g, destination));
            }

            foreach (KeyValuePair<string, Known> item in gone.OrderBy(k => k.Key.Length))
            {
                if (!handled.Contains(item.Key) && known.ContainsKey(item.Key))
                {
                    Try(item.Key, () => MoveToDeleted(item.Key, item.Value));
                }
            }

            image._known.TrimExcess();
        }

        private void Try(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is HostFolderException or IOException or UnauthorizedAccessException)
            {
                _errors.Add($"{what}: {ex.Message}");
            }
        }

        // A rename moves a name and nothing else. A new entry that only reuses the first cluster of a deleted one (its data was
        // written again) is a new file: the old content must go to .deleted, not be overwritten under a new name.
        private bool IsPlainRename(Known old, Guest guest) =>
            old.FirstCluster == guest.First && (guest.IsDirectory || old.Size == guest.Size) && !ChainDirty(guest.First);

        private bool Changed(Known known, Guest guest) =>
            known.Size != guest.Size || known.FirstCluster != guest.First || (guest.Size > 0 && ChainDirty(guest.First));

        private bool ChainDirty(int first)
        {
            foreach (int cluster in Chain(first))
            {
                long lba = image._dataStart + ((long)(cluster - 2) * image._sectorsPerCluster);
                for (int s = 0; s < image._sectorsPerCluster; s++)
                {
                    if (dirty.Contains(lba + s))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void WriteFile(Known known, Guest guest)
        {
            string target = known.Version?.PathToWrite(known.HostPath) ?? (File.Exists(known.HostPath) ? ConflictPath(known.HostPath) : known.HostPath);
            WriteChain(target, guest);
            if (known.Version is null)
            {
                known.Version = MediaFileVersion.Of(target);
            }
            else
            {
                known.Version.Wrote(known.HostPath, target); // raises the user's notification when it moved beside the file
            }

            if (!string.Equals(target, known.HostPath, StringComparison.Ordinal))
            {
                _conflicts.Add((known.HostPath, target));
                known.HostPath = target;
                known.Ref?.Path = target;
            }

            known.Size = guest.Size;
            known.FirstCluster = guest.First;
            _changes++;
        }

        private void Create(Guest guest, string destination)
        {
            EnsureSafe(destination);
            string existing = destination;
            bool taken = File.Exists(destination) || Directory.Exists(destination);
            if (guest.IsDirectory)
            {
                if (Directory.Exists(destination))
                {
                    taken = false; // the folder is there already: take it over
                }
                else if (taken)
                {
                    destination = ConflictPath(destination);
                    EnsureSafe(destination);
                    _conflicts.Add((existing, destination));
                }

                _ = Directory.CreateDirectory(destination);
                image._known[guest.Path] = new Known { HostPath = destination, IsDirectory = true };
                _changes++;
                return;
            }

            if (taken)
            {
                destination = ConflictPath(destination);
                EnsureSafe(destination);
            }

            WriteChain(destination, guest);
            MediaFileVersion version = MediaFileVersion.Of(destination);
            if (taken)
            {
                _conflicts.Add((existing, destination));
                if (File.Exists(existing))
                {
                    MediaFileVersion.Of(existing).Wrote(existing, destination); // the user's notification
                }
            }

            image._known[guest.Path] = new Known { HostPath = destination, IsDirectory = false, Size = guest.Size, FirstCluster = guest.First, Version = version };
            _changes++;
        }

        private void Rename(string oldKey, Known known, Guest guest, string destination)
        {
            string source = known.HostPath;
            if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            {
                EnsureSafe(source);
                EnsureSafe(destination);
                if (File.Exists(destination) || Directory.Exists(destination))
                {
                    string conflict = ConflictPath(destination);
                    _conflicts.Add((destination, conflict));
                    destination = conflict;
                }

                if (known.IsDirectory)
                {
                    Directory.Move(source, destination);
                }
                else
                {
                    File.Move(source, destination);
                }

                Retarget(source, destination);
                _changes++;
            }

            _ = image._known.Remove(oldKey);
            known.HostPath = destination;
            known.Ref?.Path = destination;
            known.Size = known.IsDirectory ? 0 : known.Size;
            image._known[guest.Path] = known;
        }

        // A moved folder moves everything below it: the paths (and the files the clusters are read from) follow.
        private void Retarget(string oldPath, string newPath)
        {
            string prefix = oldPath + Path.DirectorySeparatorChar;
            foreach (Known entry in image._known.Values)
            {
                string? updated = string.Equals(entry.HostPath, oldPath, StringComparison.OrdinalIgnoreCase) ? newPath
                    : entry.HostPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? Path.Combine(newPath, entry.HostPath[prefix.Length..])
                    : null;
                if (updated is not null)
                {
                    entry.HostPath = updated;
                    entry.Ref?.Path = updated;
                }
            }
        }

        private void MoveToDeleted(string key, Known known)
        {
            string source = known.HostPath;
            bool exists = known.IsDirectory ? Directory.Exists(source) : File.Exists(source);
            if (exists)
            {
                EnsureSafe(source);
                string bin = Path.Combine(image._rootFull, DeletedFolderName);
                EnsureSafe(Path.Combine(bin, "x"));
                _ = Directory.CreateDirectory(bin);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string destination = Path.Combine(bin, stamp + "-" + Path.GetFileName(source));
                for (int number = 2; File.Exists(destination) || Directory.Exists(destination); number++)
                {
                    destination = Path.Combine(bin, string.Create(CultureInfo.InvariantCulture, $"{stamp}-{number}-{Path.GetFileName(source)}"));
                }

                if (known.IsDirectory)
                {
                    Directory.Move(source, destination);
                }
                else
                {
                    File.Move(source, destination);
                }

                Retarget(source, destination); // clusters of the deleted file are still read from where it went
                _deleted.Add(destination);
                _changes++;
            }

            string below = key + "/";
            foreach (string childKey in image._known.Keys.Where(k => k.StartsWith(below, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                _ = image._known.Remove(childKey);
            }

            _ = image._known.Remove(key);
        }

        private void WriteChain(string target, Guest guest)
        {
            EnsureSafe(target);
            string temp = target + TempSuffix;
            try
            {
                using (FileStream stream = new(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long remaining = guest.Size;
                    foreach (int cluster in guest.Size > 0 ? Chain(guest.First) : [])
                    {
                        for (int s = 0; s < image._sectorsPerCluster && remaining > 0; s++)
                        {
                            ReadVirtual(image._dataStart + ((long)(cluster - 2) * image._sectorsPerCluster) + s, _sector);
                            int count = (int)Math.Min(SectorSize, remaining);
                            stream.Write(_sector, 0, count);
                            remaining -= count;
                        }
                    }

                    if (remaining > 0)
                    {
                        throw new HostFolderException($"The cluster chain of '{guest.Path}' is shorter than its size.");
                    }
                }

                File.Move(temp, target, overwrite: true);
            }
            catch
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                    // left for the next scan to skip
                }

                throw;
            }
        }

        /// <summary>Refuses a path that is outside the shared folder, below a link, or itself a link (full paths, links resolved).</summary>
        private void EnsureSafe(string path)
        {
            string full = Path.GetFullPath(path);
            string root = image._rootFull;
            if (!HostFolderPolicy.IsInside(root, full) || string.Equals(root, full, StringComparison.OrdinalIgnoreCase))
            {
                throw new HostFolderException("The target is outside the shared folder.");
            }

            string current = root;
            foreach (string part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                if (Directory.Exists(current) || File.Exists(current))
                {
                    if (new FileInfo(current).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        throw new HostFolderException("The target is below a link.");
                    }
                }
            }
        }

        private static string ConflictPath(string path)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            string name = Path.GetFileNameWithoutExtension(path);
            string extension = Path.GetExtension(path);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string candidate = Path.Combine(folder, $"{name}.conflict-{stamp}{extension}");
            for (int number = 2; File.Exists(candidate) || Directory.Exists(candidate); number++)
            {
                candidate = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{name}.conflict-{stamp}-{number}{extension}"));
            }

            return candidate;
        }
    }
}
