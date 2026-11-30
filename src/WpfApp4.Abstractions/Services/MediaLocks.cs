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
// ponytail: compares full paths, so one file reached through a link or two shares is not recognised.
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
        string wanted = Normalize(path);
        lock (Sync)
        {
            return Holders.Any(other => other.MediaInUse.Any(use =>
                !(ReferenceEquals(other, holder) && use.Slot == slot) // that drive's medium is the one being replaced
                && (writable || use.Writable)
                && string.Equals(Normalize(use.Path), wanted, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <exception cref="MediaInUseException">See <see cref="IsTaken"/>.</exception>
    public static void Claim(IMediaHolder holder, string slot, string path, bool writable)
    {
        if (IsTaken(holder, slot, path, writable))
        {
            throw new MediaInUseException($"'{Path.GetFileName(Path.TrimEndingDirectorySeparator(path))}' is in use by another drive.");
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
