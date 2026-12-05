using System.IO;
using System.Text.Json;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Persists the user's chosen hard disk C: image per PC profile in a local JSON file
/// (<c>%LOCALAPPDATA%\WpfApp4\pc-profile-media.json</c> by default) so switching profiles or
/// restarting the application restores the mounted HDD.
/// </summary>
public sealed class PcProfileMediaStore
{
    public sealed record Entry(string HardDiskPath, bool Writable = true);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;

    public PcProfileMediaStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "pc-profile-media.json"))
    {
    }

    public PcProfileMediaStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public Entry? GetHardDisk(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return null;
        }

        Dictionary<string, Entry> map = Load();
        return map.TryGetValue(profileId, out Entry? entry) && !string.IsNullOrWhiteSpace(entry.HardDiskPath)
            ? entry
            : null;
    }

    public void SetHardDisk(string? profileId, string? hardDiskPath, bool writable)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return;
        }

        Dictionary<string, Entry> map = Load();
        if (string.IsNullOrWhiteSpace(hardDiskPath))
        {
            if (!map.Remove(profileId))
            {
                return;
            }
        }
        else
        {
            map[profileId] = new Entry(Path.GetFullPath(hardDiskPath), writable);
        }

        Save(map);
    }

    private Dictionary<string, Entry> Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new(StringComparer.OrdinalIgnoreCase);
            }

            string json = File.ReadAllText(_filePath);
            Dictionary<string, Entry>? parsed = JsonSerializer.Deserialize<Dictionary<string, Entry>>(json, JsonOptions);
            return parsed is null
                ? new(StringComparer.OrdinalIgnoreCase)
                : new(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save(Dictionary<string, Entry> map)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_filePath, JsonSerializer.Serialize(map, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Local media preference is best-effort; never crash the emulator UI if LocalAppData is read-only.
        }
    }
}
