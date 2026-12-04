using System.IO;

namespace WpfApp4.Services;

/// <summary>A file or folder in a drive. <see cref="Slot"/> names the drive within its machine.</summary>
public readonly record struct MediaUse(string Slot, string Path, bool Writable);

/// <summary>A machine session with drives. It is asked under <see cref="MediaLocks.Sync"/> and takes its own lock there.</summary>
public interface IMediaHolder
{
    IReadOnlyList<MediaUse> MediaInUse { get; }
}

/// <summary>Another drive has the file and one of the two would write to it.</summary>
public sealed class MediaInUseException : IOException
{
    /// <summary>The resource key of the message; sessions without localization report it as their error.</summary>
    public const string MessageKey = "Media_ErrorInUse";

    /// <summary>A session's last error as the user should read it.</summary>
    public static string Describe(string? lastError, string path, ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        return lastError == MessageKey ? localization.Format(MessageKey, Path.GetFileName(path)) : lastError ?? string.Empty;
    }

    public MediaInUseException()
    {
    }

    public MediaInUseException(string message)
        : base(message)
    {
    }

    public MediaInUseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// A medium that a drive may write is in that drive only, among all machines; read-only ones can be in several. Drives
/// hold their own copy of an image and write it back, so two of them would drop each other's changes.
/// <para>
/// There is no list of locked files: the live sessions are asked what is in their drives, so ejecting, swapping or
/// removing a machine cannot leave a lock behind. To insert: take <see cref="Sync"/> (before the session's own lock),
/// call <see cref="Claim"/>, then insert.
/// </para>
/// </summary>
public static class MediaLocks
{
    private static readonly HashSet<IMediaHolder> Holders = [];

    public static Lock Sync { get; } = new();

    public static void Register(IMediaHolder holder)
    {
        ArgumentNullException.ThrowIfNull(holder);
        lock (Sync)
        {
            _ = Holders.Add(holder);
        }
    }

    public static void Unregister(IMediaHolder holder)
    {
        lock (Sync)
        {
            _ = Holders.Remove(holder);
        }
    }

    /// <summary>True when <paramref name="slot"/> of <paramref name="holder"/> may not have the medium now.</summary>
    public static bool IsTaken(IMediaHolder holder, string slot, string path, bool writable)
    {
        ArgumentNullException.ThrowIfNull(holder);
        MediaUse wanted = new(slot, path, writable);
        string identity = FileIdentity.Of(path);
        lock (Sync)
        {
            return Holders.Any(other => other.MediaInUse.Any(use =>
                !(ReferenceEquals(other, holder) && use.Slot == slot) // that drive's medium is the one being replaced
                && Conflict(wanted, identity, use)));
        }
    }

    private static bool Conflict(MediaUse wanted, string identity, MediaUse use)
    {
        string other = FileIdentity.Of(use.Path);
        if (identity == other)
        {
            return wanted.Writable || use.Writable;
        }

        // A host folder shared as a hard disk: one writing folder at a time, and a folder inside another is the same data.
        if ((IsHostFolder(wanted.Slot) || IsHostFolder(use.Slot)) && (wanted.Writable || use.Writable) && Nested(wanted.Path, use.Path))
        {
            return true;
        }

        // A drive that is a folder (CP/M) reaches the files in it. Only a writing one can harm what another drive holds.
        return (wanted.Writable && Reaches(wanted.Path, identity, use.Path, other))
            || (use.Writable && Reaches(use.Path, other, wanted.Path, identity));
    }

    /// <summary>Slot prefix of a drive that is a host folder shown as a hard disk (<see cref="MediaUse.Slot"/>).</summary>
    public const string HostFolderSlotPrefix = "folder:";

    private static bool IsHostFolder(string slot) => slot.StartsWith(HostFolderSlotPrefix, StringComparison.Ordinal);

    private static bool Nested(string a, string b)
    {
        string first = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a));
        string second = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b));
        return first.StartsWith(second + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || second.StartsWith(first + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // CP/M uses the files directly in its folder and in the USER01-USER15 folders below it, and no others.
    private static bool Reaches(string folder, string folderIdentity, string target, string targetIdentity)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        bool targetIsFolder = Directory.Exists(target);
        string? container = targetIsFolder
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(target))
            : Path.GetDirectoryName(Path.GetFullPath(target));
        if (container is null)
        {
            return false;
        }

        if (!targetIsFolder && FileIdentity.Of(container) == folderIdentity)
        {
            return true;
        }

        return targetIdentity != folderIdentity && IsUserArea(container)
            && Path.GetDirectoryName(container) is { } parent && FileIdentity.Of(parent) == folderIdentity;
    }

    private static bool IsUserArea(string folder) =>
        Path.GetFileName(folder) is { Length: 6 } name && name.StartsWith("USER", StringComparison.OrdinalIgnoreCase)
        && char.IsAsciiDigit(name[4]) && char.IsAsciiDigit(name[5]);

    /// <exception cref="MediaInUseException">See <see cref="IsTaken"/>.</exception>
    public static void Claim(IMediaHolder holder, string slot, string path, bool writable)
    {
        if (IsTaken(holder, slot, path, writable))
        {
            throw new MediaInUseException($"'{Path.GetFileName(Path.TrimEndingDirectorySeparator(path))}' is in use by another drive.");
        }
    }
}
