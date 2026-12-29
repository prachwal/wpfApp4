using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services;

/// <summary>
/// Built-in presets (read only) plus the user's profiles, one <c>&lt;id&gt;.json</c> file each in the library directory
/// (<c>%LOCALAPPDATA%\WpfApp4\configurations</c>). The file name comes only from a validated id, never from file content.
/// A file that cannot be read, or whose name and id differ, is skipped and logged. Files changed outside the app are seen
/// after the next <see cref="Save"/>, <see cref="Delete"/> or <see cref="Refresh"/>.
/// </summary>
public sealed partial class ConfigurationStore : IConfigurationStore
{
    private readonly IReadOnlyList<MachineConfiguration> _presets;
    private readonly string _directory;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private List<MachineConfiguration>? _users;
    private List<MachineConfiguration>? _overrides;

    public ConfigurationStore(IEnumerable<MachineConfiguration> presets, string directory, ILogger<ConfigurationStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _presets = [.. presets.Select(preset => preset with { BuiltIn = true })];
        _directory = Path.GetFullPath(directory);
        _logger = logger ?? NullLogger<ConfigurationStore>.Instance;
    }

    public event Action? Changed;

    /// <summary>The library directory (full path); the only place profiles are written to.</summary>
    public string LibraryDirectory => _directory;

    public IReadOnlyList<MachineConfiguration> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _presets, .. Users()];
            }
        }
    }

    public MachineConfiguration? Find(string id) =>
        All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the directory again.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            _users = null;
            _overrides = null;
        }

        Changed?.Invoke();
    }

    /// <summary>Merges <paramref name="catalog"/> presets with matching disk files in the library directory.</summary>
    public IReadOnlyList<ResolvedProfile> ResolveForCatalog(ConfigurationCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock (_gate)
        {
            List<MachineConfiguration> users = Users();
            List<MachineConfiguration> overrides = _overrides ?? [];
            Dictionary<string, MachineConfiguration> disk = new(StringComparer.OrdinalIgnoreCase);
            foreach (MachineConfiguration item in overrides)
            {
                disk[item.Id] = item;
            }

            foreach (MachineConfiguration item in users)
            {
                disk[item.Id] = item;
            }

            List<ResolvedProfile> result = [];
            HashSet<string> consumed = new(StringComparer.OrdinalIgnoreCase);
            foreach (MachineConfiguration preset in catalog.Presets)
            {
                if (disk.TryGetValue(preset.Id, out MachineConfiguration? file) && catalog.Board(file.BoardKey) is not null)
                {
                    result.Add(new ResolvedProfile(file, preset, ProfileOrigin.ModifiedBuiltIn));
                    _ = consumed.Add(file.Id);
                }
                else
                {
                    result.Add(new ResolvedProfile(preset, preset, ProfileOrigin.BuiltIn));
                }
            }

            foreach (MachineConfiguration item in disk.Values)
            {
                if (!consumed.Contains(item.Id) && catalog.Board(item.BoardKey) is not null)
                {
                    result.Add(new ResolvedProfile(item, null, ProfileOrigin.Custom));
                }
            }

            return result;
        }
    }

    public void Save(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string path = PathFor(configuration.Id);
        if (_presets.Any(preset => string.Equals(preset.Id, configuration.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"'{configuration.Id}' is a built-in preset and cannot be replaced.");
        }

        WriteFile(path, configuration);
    }

    /// <summary>Writes <c>&lt;id&gt;.json</c> for either a custom profile or a built-in preset override.</summary>
    public void SaveUserProfile(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        WriteFile(PathFor(configuration.Id), configuration);
    }

    /// <summary>Deletes the override file <c>&lt;id&gt;.json</c> if it exists and raises <see cref="Changed"/>.</summary>
    public bool ResetOverride(string id)
    {
        string path = PathFor(id);
        bool existed;
        lock (_gate)
        {
            existed = File.Exists(path);
            if (!existed)
            {
                return false;
            }

            File.Delete(path);
            _users = null;
            _overrides = null;
        }

        Changed?.Invoke();
        return true;
    }

    private void WriteFile(string path, MachineConfiguration configuration)
    {
        // The write goes through File.Move, which replaces a link instead of following it; the temporary file is the one that could be a link.
        // ponytail: check then write, not atomic against a link planted in between; the directory is the user's own.
        if (new FileInfo(path + ".tmp").LinkTarget is not null)
        {
            throw new IOException($"'{path}.tmp' is a link; refusing to write through it.");
        }

        ConfigurationFile.Write(path, configuration with { BuiltIn = false });
        Refresh();
    }

    public void Delete(string id)
    {
        if (_presets.Any(preset => string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"'{id}' is a built-in preset and cannot be deleted.");
        }

        File.Delete(PathFor(id));
        Refresh();
    }

    /// <summary>A free id: the name as a slug, with a number when it is taken.</summary>
    public string NewId(string name)
    {
        StringBuilder slug = new();
        foreach (char c in (name ?? string.Empty).ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                _ = slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                _ = slug.Append('-');
            }
        }

        string stem = slug.ToString().Trim('-');
        stem = stem.Length == 0 ? "configuration" : stem[..Math.Min(stem.Length, ConfigurationFile.MaxIdLength - 5)].TrimEnd('-');
        HashSet<string> taken = [.. All.Select(item => item.Id)];
        string id = stem;
        for (int n = 2; taken.Contains(id); n++)
        {
            id = $"{stem}-{n}";
        }

        return id;
    }

    private string PathFor(string id)
    {
        if (!ConfigurationFile.IsValidIdentifier(id))
        {
            throw new ArgumentException($"'{id}' is not a valid configuration id.", nameof(id));
        }

        return Path.Combine(_directory, id + ".json");
    }

    private List<MachineConfiguration> Users()
    {
        if (_users is not null)
        {
            return _users;
        }

        _users = [];
        _overrides = [];
        if (!Directory.Exists(_directory))
        {
            return _users;
        }

        foreach (string file in Directory.EnumerateFiles(_directory, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                MachineConfiguration configuration = ConfigurationFile.Read(file);
                if (!string.Equals(configuration.Id + ".json", Path.GetFileName(file), StringComparison.Ordinal))
                {
                    LogSkipped(file, "the file name differs from the id inside");
                }
                else if (_users.Concat(_overrides).Any(item => string.Equals(item.Id, configuration.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    LogSkipped(file, "the id is already taken");
                }
                else if (_presets.Any(preset => string.Equals(preset.Id, configuration.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    // Keep the override for ResolveForCatalog while preserving legacy All/log behavior for built-in collisions.
                    _overrides.Add(configuration with { BuiltIn = false });
                    LogSkipped(file, "the id is already taken");
                }
                else
                {
                    _users.Add(configuration);
                }
            }
            catch (ConfigurationFileException exception)
            {
                LogSkipped(file, exception.Message);
            }
        }

        return _users;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Configuration file {File} skipped: {Reason}")]
    private partial void LogSkipped(string file, string reason);
}
