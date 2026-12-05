using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Persisted per-profile media selections (hard disk C:, floppy drives A:/B:, and CD-ROM).
/// </summary>
public sealed record PcProfileMediaEntry(
    string? HardDiskPath = null,
    bool HardDiskWritable = true,
    string? FloppyAPath = null,
    bool FloppyAWritable = false,
    string? FloppyBPath = null,
    bool FloppyBWritable = false,
    string? CdRomPath = null)
{
    /// <summary>Legacy field from earlier <c>pc-profile-media.json</c> files that only stored HDD writability as <c>Writable</c>.</summary>
    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Writable { get; init; }

    [JsonIgnore]
    internal bool HasAnyMedia =>
        !string.IsNullOrWhiteSpace(HardDiskPath)
        || !string.IsNullOrWhiteSpace(FloppyAPath)
        || !string.IsNullOrWhiteSpace(FloppyBPath)
        || !string.IsNullOrWhiteSpace(CdRomPath);
}

/// <summary>
/// Persists the user's chosen media (HDD C:, floppies A:/B:, CD-ROM) per PC profile in a local JSON file
/// (<c>%LOCALAPPDATA%\WpfApp4\pc-profile-media.json</c> by default) so switching profiles or
/// restarting the application restores mounted media.
/// </summary>
public sealed class PcProfileMediaStore
{
    public sealed record Entry(string HardDiskPath, bool Writable = true);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Lock _sync = new();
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

    public PcProfileMediaEntry? GetEntry(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return null;
        }

        lock (_sync)
        {
            Dictionary<string, PcProfileMediaEntry> map = Load();
            return map.TryGetValue(profileId, out PcProfileMediaEntry? entry) && entry.HasAnyMedia
                ? entry
                : null;
        }
    }

    public Entry? GetHardDisk(string? profileId) =>
        GetEntry(profileId) is { HardDiskPath: { Length: > 0 } path } entry
            ? new Entry(path, entry.HardDiskWritable)
            : null;

    public void SetHardDisk(string? profileId, string? hardDiskPath, bool writable)
    {
        string? normalized = NormalizePath(hardDiskPath);
        UpdateEntry(profileId, entry => entry with
        {
            HardDiskPath = normalized,
            HardDiskWritable = normalized is not null && writable,
            Writable = null,
        });
    }

    public void SetFloppy(string? profileId, int driveIndex, string? floppyPath, bool writable)
    {
        if (driveIndex is not (0 or 1))
        {
            return;
        }

        string? normalized = NormalizePath(floppyPath);
        UpdateEntry(profileId, entry => driveIndex == 0
            ? entry with { FloppyAPath = normalized, FloppyAWritable = normalized is not null && writable }
            : entry with { FloppyBPath = normalized, FloppyBWritable = normalized is not null && writable });
    }

    public void SetCdRom(string? profileId, string? cdRomPath)
    {
        string? normalized = NormalizePath(cdRomPath);
        UpdateEntry(profileId, entry => entry with { CdRomPath = normalized });
    }

    private void UpdateEntry(string? profileId, Func<PcProfileMediaEntry, PcProfileMediaEntry> update)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return;
        }

        lock (_sync)
        {
            Dictionary<string, PcProfileMediaEntry> map = Load();
            PcProfileMediaEntry current = map.TryGetValue(profileId, out PcProfileMediaEntry? existing)
                ? existing
                : new PcProfileMediaEntry();
            PcProfileMediaEntry updated = update(current);

            if (!updated.HasAnyMedia)
            {
                if (!map.Remove(profileId))
                {
                    return;
                }
            }
            else
            {
                map[profileId] = updated;
            }

            Save(map);
        }
    }

    private static string? NormalizePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);

    private Dictionary<string, PcProfileMediaEntry> Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new(StringComparer.OrdinalIgnoreCase);
            }

            string json = File.ReadAllText(_filePath);
            Dictionary<string, PcProfileMediaEntry>? parsed = JsonSerializer.Deserialize<Dictionary<string, PcProfileMediaEntry>>(json, JsonOptions);
            if (parsed is null)
            {
                return new(StringComparer.OrdinalIgnoreCase);
            }

            Dictionary<string, PcProfileMediaEntry> normalized = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string key, PcProfileMediaEntry value) in parsed)
            {
                normalized[key] = value.Writable is { } legacyWritable
                    ? value with { HardDiskWritable = legacyWritable, Writable = null }
                    : value;
            }

            return normalized;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save(Dictionary<string, PcProfileMediaEntry> map)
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
