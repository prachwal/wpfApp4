namespace WpfApp4.Emu.Machines.Pc;

/// <summary>The host folder cannot be used as a disk (path refused, too big, too many entries). The message is for the log and the status line.</summary>
public sealed class HostFolderException : IOException
{
    public HostFolderException()
    {
    }

    public HostFolderException(string message)
        : base(message)
    {
    }

    public HostFolderException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Which host folder a configuration may share as a hard disk (T17.13). The file of a configuration is untrusted data, so its
/// <c>path</c> must be relative, carry no <c>..</c> and stay below the image directory once links are resolved. Pure: reads
/// the file system only to look at links.
/// </summary>
public static class HostFolderPolicy
{
    public const int MaxPathLength = 260;

    /// <summary>
    /// Full path of <paramref name="relative"/> below <paramref name="root"/> (the folder need not exist).
    /// </summary>
    /// <exception cref="HostFolderException">Rooted path, drive, <c>..</c>, empty or Windows-forbidden segment, or a link leading out of <paramref name="root"/>.</exception>
    public static string Resolve(string root, string? relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (string.IsNullOrWhiteSpace(relative) || relative.Length > MaxPathLength)
        {
            throw new HostFolderException("The folder path is empty or too long.");
        }

        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.StartsWith('/') || relative.StartsWith('\\'))
        {
            throw new HostFolderException("The folder path must be relative to the image directory.");
        }

        string[] segments = relative.Split('/', '\\');
        char[] invalid = Path.GetInvalidFileNameChars();
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment is "." or ".." || segment.IndexOfAny(invalid) >= 0 || segment[^1] is ' ' or '.')
            {
                throw new HostFolderException($"The folder path has a forbidden part: '{segment}'.");
            }
        }

        string rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(rootFull, relative)));
        if (!IsInside(rootFull, full) || string.Equals(rootFull, full, StringComparison.OrdinalIgnoreCase))
        {
            throw new HostFolderException("The folder is outside the image directory.");
        }

        // ponytail: only the root itself and the parts below it are checked for links; links above the root are the user's own layout.
        string realRoot = LinkTarget(rootFull) ?? rootFull;
        string current = rootFull;
        foreach (string segment in segments)
        {
            current = Path.Combine(current, segment);
            if (!Directory.Exists(current))
            {
                break;
            }

            if (LinkTarget(current) is { } target && !IsInside(realRoot, target))
            {
                throw new HostFolderException("The folder is a link that leads outside the image directory.");
            }
        }

        return full;
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="root"/> or below it (full paths, no trailing separator).</summary>
    public static bool IsInside(string root, string path) =>
        string.Equals(root, path, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Final target of a link (symbolic link or junction), or null for an ordinary folder or a file.</summary>
    public static string? LinkTarget(string path)
    {
        try
        {
            FileSystemInfo? target = new DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true);
            return target is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.FullName));
        }
        catch (IOException)
        {
            return string.Empty; // a link that cannot be followed counts as leading nowhere safe
        }
    }
}
