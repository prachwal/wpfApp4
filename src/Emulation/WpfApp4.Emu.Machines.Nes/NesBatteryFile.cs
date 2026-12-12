using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Nes;

/// <summary>What a battery save write produced: the file written, and whether it is a conflict copy beside the save.</summary>
public sealed record NesBatterySaveResult(string Path, bool IsConflict);

/// <summary>
/// The battery save of one cartridge: <c>&lt;rom&gt;.sav</c> beside the ROM (the Mega Drive <c>.srm</c> rule). A save of the right
/// size is loaded; a file of another size is ignored. A save is written atomically; when the file changed outside since it was
/// read, the data goes to <c>&lt;rom&gt;.conflict-&lt;time&gt;.sav</c> instead and the external file is left alone.
/// Plain file I/O only: the session owns the timing (<see cref="IsDueForSave"/>) and the lock on the media.
/// </summary>
public sealed class NesBatteryFile
{
    /// <summary>Time without a write after which a dirty battery RAM is saved.</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);

    private readonly string _savePath;
    private MediaFileVersion _version = MediaFileVersion.Unseen();

    public NesBatteryFile(string romPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(romPath);
        _savePath = Path.ChangeExtension(romPath, ".sav");
        CurrentPath = _savePath;
    }

    /// <summary>The file the next save writes to: the save beside the ROM, or the conflict copy after a conflict.</summary>
    public string CurrentPath { get; private set; }

    /// <summary>
    /// True when the RAM is dirty and no write happened for <see cref="SaveDelay"/>. The session calls it on its tick with the
    /// time of the last battery RAM write, and calls <see cref="Save"/> when it says so.
    /// </summary>
    public static bool IsDueForSave(bool dirty, DateTime lastWriteUtc, DateTime nowUtc) => dirty && nowUtc - lastWriteUtc >= SaveDelay;

    /// <summary>
    /// Loads the save when it is there and has exactly <paramref name="expectedSize"/> bytes. Any other file counts as unseen
    /// (a later save goes beside it, never over it), as does a missing one.
    /// </summary>
    public bool TryLoad(int expectedSize, out byte[] data)
    {
        data = [];
        // Size is checked from the file info first, so a foreign file is not read at all.
        FileInfo info = new(CurrentPath);
        if (!info.Exists || info.Length != expectedSize)
        {
            _version = MediaFileVersion.Unseen();
            return false;
        }

        // MediaFileVersion hashes the file by path, so the bytes are read after it, not hashed from the same buffer. A change in
        // between leaves the version older than the data, and the next save then sees the file as changed (safe side).
        _version = MediaFileVersion.Of(CurrentPath);
        byte[] bytes = File.ReadAllBytes(CurrentPath);
        if (bytes.Length == expectedSize)
        {
            data = bytes;
            return true;
        }

        _version = MediaFileVersion.Unseen();
        return false;
    }

    /// <summary>Writes <paramref name="data"/> atomically (temp file, then move over the save). A failed write leaves no temp file.</summary>
    public NesBatterySaveResult Save(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        string destination = _version.PathToWrite(CurrentPath);
        string temp = destination + ".tmp";
        bool moved = false;
        try
        {
            File.WriteAllBytes(temp, data);
            File.Move(temp, destination, overwrite: true);
            moved = true;
        }
        finally
        {
            if (!moved && File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        _version.Wrote(CurrentPath, destination);

        bool conflict = !string.Equals(CurrentPath, destination, StringComparison.Ordinal);
        CurrentPath = destination;
        return new NesBatterySaveResult(destination, conflict);
    }
}
