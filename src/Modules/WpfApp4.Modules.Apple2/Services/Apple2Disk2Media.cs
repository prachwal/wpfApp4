using System.IO;
using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2.Services;

internal sealed record Apple2Disk2MediaState(string Path, bool Writable, byte[] Contents, byte[]? FileHash);

internal sealed class Apple2Disk2Media
{
    private readonly bool _prodosOrder;
    private readonly int _sectorsPerTrack;
    private readonly byte[] _contents;
    private MediaFileVersion? _version;
    private string _path;

    private Apple2Disk2Media(string path, bool writable, bool prodosOrder, int sectorsPerTrack, byte[] contents)
    {
        _path = path;
        Writable = writable;
        _prodosOrder = prodosOrder;
        _sectorsPerTrack = sectorsPerTrack;
        _contents = contents;
    }

    public string Path => _path;
    public bool Writable { get; }
    public int SectorsPerTrack => _sectorsPerTrack;

    public Apple2Disk2MediaState CaptureState() => new(_path, Writable, _contents.ToArray(),
        Writable && File.Exists(_path) ? SHA256.HashData(File.ReadAllBytes(_path)) : null);

    public static Apple2Disk2Media RestoreState(Apple2Disk2MediaState state, out bool writable)
    {
        if (!System.IO.Path.IsPathFullyQualified(state.Path)) throw new InvalidDataException("Invalid Disk II state image.");
        string extension = System.IO.Path.GetExtension(state.Path);
        bool prodosOrder = extension.Equals(".po", StringComparison.OrdinalIgnoreCase);
        bool is13Sector = extension.Equals(".d13", StringComparison.OrdinalIgnoreCase);
        int sectorsPerTrack = is13Sector ? Apple2Disk2Codec13.SectorCount : Apple2Disk2Card.SectorCount;
        int expectedImageSize = is13Sector ? Apple2Disk2Codec13.ImageSize : Apple2Disk2Card.ImageSize;
        if (state.Contents is not { } contents || contents.Length != expectedImageSize
            || (!prodosOrder && !is13Sector && !IsDosOrderExtension(extension)))
            throw new InvalidDataException("Invalid Disk II state image.");
        writable = state.Writable && (!File.Exists(state.Path) || !new FileInfo(state.Path).IsReadOnly);
        MediaFileVersion version = MediaFileVersion.Unseen();
        if (File.Exists(state.Path))
        {
            byte[] current = File.ReadAllBytes(state.Path);
            if ((state.FileHash is not null && SHA256.HashData(current).AsSpan().SequenceEqual(state.FileHash))
                || current.AsSpan().SequenceEqual(state.Contents)) version = MediaFileVersion.Of(state.Path);
        }
        Apple2Disk2Media media = new(state.Path, writable, prodosOrder, sectorsPerTrack, contents.ToArray()) { _version = writable ? version : null };
        return media;
    }

    public static Apple2Disk2Media Open(string filePath, bool writable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string extension = System.IO.Path.GetExtension(filePath);
        bool prodosOrder = extension.Equals(".po", StringComparison.OrdinalIgnoreCase);
        bool is13Sector = extension.Equals(".d13", StringComparison.OrdinalIgnoreCase);
        int sectorsPerTrack = is13Sector ? Apple2Disk2Codec13.SectorCount : Apple2Disk2Card.SectorCount;
        int expectedImageSize = is13Sector ? Apple2Disk2Codec13.ImageSize : Apple2Disk2Card.ImageSize;
        if (!prodosOrder && !is13Sector && !IsDosOrderExtension(extension))
            throw new InvalidDataException("Disk II accepts .do/.dsk/.po 16-sector images or .d13 13-sector images.");
        string fullPath = System.IO.Path.GetFullPath(filePath);
        byte[] contents = File.ReadAllBytes(fullPath);
        if (contents.Length != expectedImageSize)
            throw new InvalidDataException(is13Sector
                ? "A 13-sector .d13 image must be exactly 116,480 bytes."
                : "A 16-sector Disk II image must be exactly 140 KiB.");
        return new Apple2Disk2Media(fullPath, writable, prodosOrder, sectorsPerTrack, contents)
        {
            _version = writable ? MediaFileVersion.Of(fullPath) : null
        };
    }

    private static bool IsDosOrderExtension(string extension) =>
        extension.Equals(".do", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".dsk", StringComparison.OrdinalIgnoreCase);

    public void InsertInto(Apple2Disk2Card card, int drive)
    {
        if (card.SectorsPerTrack != _sectorsPerTrack)
            throw new InvalidOperationException("Disk image sector count does not match the installed Disk II PROM pair.");
        byte[][] tracks = _sectorsPerTrack == Apple2Disk2Codec13.SectorCount
            ? Apple2Disk2Codec13.Encode(_contents)
            : Apple2Disk2Codec.Encode(_contents, _prodosOrder);
        for (int track = 0; track < tracks.Length; track++) card.SetTrack(drive, track, tracks[track]);
        card.SetWriteProtected(drive, !Writable);
    }

    public bool SaveFrom(Apple2Disk2Card card, int drive)
    {
        if (!Writable || !card.HasUnsavedChanges(drive)) return false;
        byte[][] tracks = new byte[Apple2Disk2Card.TrackCount][];
        for (int track = 0; track < tracks.Length; track++) tracks[track] = card.CopyTrack(drive, track) ?? [];
        byte[] updated = _sectorsPerTrack == Apple2Disk2Codec13.SectorCount
            ? Apple2Disk2Codec13.Decode(tracks, _contents)
            : Apple2Disk2Codec.Decode(tracks, _prodosOrder, _contents);
        string target = _version!.PathToWrite(_path);
        if (target == _path && !File.Exists(_path + ".bak")) File.Copy(_path, _path + ".bak");
        File.WriteAllBytes(target, updated);
        _version.Wrote(_path, target);
        _path = target;
        updated.CopyTo(_contents, 0);
        card.MarkSaved(drive);
        return true;
    }
}
