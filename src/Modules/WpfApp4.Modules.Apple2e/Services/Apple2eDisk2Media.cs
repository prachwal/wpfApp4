using System.IO;
using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2e.Services;

internal sealed record Apple2eDisk2MediaState(string Path, bool Writable, byte[] Contents, byte[]? FileHash);

internal sealed class Apple2eDisk2Media
{
    private readonly bool _prodosOrder;
    private readonly byte[] _contents;
    private MediaFileVersion? _version;
    private string _path;

    private Apple2eDisk2Media(string path, bool writable, bool prodosOrder, byte[] contents)
    {
        _path = path;
        Writable = writable;
        _prodosOrder = prodosOrder;
        _contents = contents;
    }

    public string Path => _path;
    public bool Writable { get; }

    public byte[][] EncodeTracks() => Apple2eDisk2Codec.Encode(_contents, _prodosOrder);

    public Apple2eDisk2MediaState CaptureState() => new(_path, Writable, _contents.ToArray(),
        Writable && File.Exists(_path) ? SHA256.HashData(File.ReadAllBytes(_path)) : null);

    public static Apple2eDisk2Media RestoreState(Apple2eDisk2MediaState state, out bool writable)
    {
        if (!System.IO.Path.IsPathFullyQualified(state.Path)) throw new InvalidDataException("Invalid Disk II state image.");
        string extension = System.IO.Path.GetExtension(state.Path);
        bool prodosOrder = extension.Equals(".po", StringComparison.OrdinalIgnoreCase);
        if (state.Contents is not { Length: Apple2Disk2Card.ImageSize } contents || (!prodosOrder && !IsDosOrderExtension(extension)))
            throw new InvalidDataException("Invalid Disk II state image.");
        writable = state.Writable && (!File.Exists(state.Path) || !new FileInfo(state.Path).IsReadOnly);
        MediaFileVersion version = MediaFileVersion.Unseen();
        if (File.Exists(state.Path))
        {
            byte[] current = File.ReadAllBytes(state.Path);
            if ((state.FileHash is not null && SHA256.HashData(current).AsSpan().SequenceEqual(state.FileHash))
                || current.AsSpan().SequenceEqual(state.Contents)) version = MediaFileVersion.Of(state.Path);
        }
        return new Apple2eDisk2Media(state.Path, writable, prodosOrder, contents.ToArray()) { _version = writable ? version : null };
    }

    public static Apple2eDisk2Media Open(string filePath, bool writable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string extension = System.IO.Path.GetExtension(filePath);
        bool prodosOrder = extension.Equals(".po", StringComparison.OrdinalIgnoreCase);
        if (!prodosOrder && !IsDosOrderExtension(extension))
            throw new InvalidDataException("Disk II accepts .do/.dsk/.po 16-sector images.");
        string fullPath = System.IO.Path.GetFullPath(filePath);
        byte[] contents = File.ReadAllBytes(fullPath);
        if (contents.Length != Apple2Disk2Card.ImageSize)
            throw new InvalidDataException("A 16-sector Disk II image must be exactly 140 KiB.");
        return new Apple2eDisk2Media(fullPath, writable, prodosOrder, contents)
        {
            _version = writable ? MediaFileVersion.Of(fullPath) : null
        };
    }

    public void Save(byte[][] tracks, string? targetPath = null)
    {
        byte[] decoded = Apple2eDisk2Codec.Decode(tracks, _prodosOrder, _contents);
        string destination = targetPath ?? _path;
        if (targetPath is null && _version is { } version)
        {
            destination = version.PathToWrite(destination);
            File.WriteAllBytes(destination, decoded);
            version.Wrote(_path, destination);
        }
        else
        {
            File.WriteAllBytes(destination, decoded);
            _version = MediaFileVersion.Of(destination);
        }
        Buffer.BlockCopy(decoded, 0, _contents, 0, decoded.Length);
        _path = destination;
    }

    private static bool IsDosOrderExtension(string extension) =>
        extension.Equals(".do", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".dsk", StringComparison.OrdinalIgnoreCase);
}
