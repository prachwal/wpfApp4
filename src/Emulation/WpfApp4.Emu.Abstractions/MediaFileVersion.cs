using System.Globalization;
using System.Security.Cryptography;

namespace WpfApp4.Emu.Abstractions;

/// <summary>
/// What a drive last saw in its file. A drive holds its own copy of an image, so writing it over a file that something
/// else changed meanwhile would drop that change. Before writing it asks <see cref="PathToWrite"/>: a changed file is
/// left alone and the drive carries on in a new file beside it, so neither version is lost.
/// </summary>
// ponytail: after the drive's own write only size and write time are compared, since hashing a whole disk image per sector
// is too slow; a change that keeps both goes unseen, and a touched file with the same bytes counts as changed.
public sealed class MediaFileVersion
{
    private byte[]? _hash; // null after a write of the drive: the size and time stamp decide
    private long _length;
    private DateTime _writeTimeUtc;

    private MediaFileVersion(byte[]? hash, string path)
    {
        _hash = hash;
        Stamp(path);
    }

    /// <summary>Raised, on the thread that wrote, after a drive moved to a new file: (changed file, file now written).</summary>
    public static event Action<string, string>? ChangedOutside;

    /// <summary>The file as it is now; call right after reading it.</summary>
    public static MediaFileVersion Of(string path) => new(Hash(path), path);

    /// <summary>
    /// For a drive that has not read the file's current contents (a state saved with other bytes, or a file that was missing
    /// then): any file that exists now counts as changed, so writes go beside it.
    /// </summary>
    public static MediaFileVersion Unseen() => new();

    private MediaFileVersion() => _length = -1;

    /// <summary><paramref name="path"/>, or a free name beside it when the file is no longer what the drive left there.</summary>
    public string PathToWrite(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // A deleted file is simply written again: there is nothing in it to lose.
        if (!File.Exists(path) || Unchanged(path))
        {
            return path;
        }

        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string name = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string candidate = Path.Combine(folder, $"{name}.conflict-{stamp}{extension}");
        for (int number = 2; File.Exists(candidate); number++)
        {
            candidate = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{name}.conflict-{stamp}-{number}{extension}"));
        }

        return candidate;
    }

    /// <summary>Call after a successful write to <paramref name="written"/>, the answer for <paramref name="path"/>.</summary>
    public void Wrote(string path, string written)
    {
        _hash = null;
        Stamp(written);
        if (!string.Equals(path, written, StringComparison.Ordinal))
        {
            ChangedOutside?.Invoke(path, written);
        }
    }

    private bool Unchanged(string path)
    {
        FileInfo info = new(path);
        if (info.Length == _length && info.LastWriteTimeUtc == _writeTimeUtc)
        {
            return true;
        }

        return _hash is not null && Hash(path).AsSpan().SequenceEqual(_hash);
    }

    private void Stamp(string path)
    {
        FileInfo info = new(path);
        _length = info.Length;
        _writeTimeUtc = info.LastWriteTimeUtc;
    }

    private static byte[] Hash(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(stream);
    }
}
