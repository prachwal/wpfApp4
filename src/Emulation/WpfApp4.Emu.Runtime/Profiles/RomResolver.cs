using System.Text.Json;

namespace WpfApp4.Emu.Runtime.Profiles;

public sealed class RomResolver
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly string _romDirectory;
    private readonly Dictionary<string, string> _manifest;
    private readonly Dictionary<string, byte[]> _images = new(StringComparer.OrdinalIgnoreCase);

    public RomResolver(string romDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(romDirectory);
        _romDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(romDirectory));
        var manifestPath = Path.Combine(_romDirectory, "manifest.json");
        _manifest = LoadManifest(manifestPath);
    }

    public byte[] Resolve(string name, string profileName)
    {
        if (_images.TryGetValue(name, out var image)) return image.ToArray();

        if (name.StartsWith("inline:", StringComparison.OrdinalIgnoreCase))
        {
            try { return Convert.FromHexString(name[7..]); }
            catch (FormatException exception) { throw new ProfileException($"Profil '{profileName}': nieprawidłowy inline ROM '{name}'.", exception); }
        }

        var relative = _manifest.TryGetValue(name, out var file) ? file : name;
        var path = Path.GetFullPath(Path.Combine(_romDirectory, relative));
        var rootPrefix = Path.EndsInDirectorySeparator(_romDirectory) ? _romDirectory : _romDirectory + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(rootPrefix, pathComparison))
            throw new ProfileException($"Profil '{profileName}': ścieżka ROM '{name}' wychodzi poza katalog roms.");
        if (!File.Exists(path)) throw new ProfileException($"Brak ROM '{name}' (profil '{profileName}') w katalogu '{_romDirectory}'. Dodaj lokalny obraz firmware'u, do którego masz prawa.");
        try
        {
            EnsureNoReparsePoints(path, name, profileName, pathComparison);
            return File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { throw new ProfileException($"Nie można odczytać ROM '{name}' (profil '{profileName}'): {exception.Message}", exception); }
    }

    public void Register(string name, ReadOnlyMemory<byte> image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.StartsWith("inline:", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Nazwa obrazu ROM nie może zaczynać się od 'inline:'.", nameof(name));
        _images[name] = image.ToArray();
    }

    private sealed record ManifestEntry(string Name, string File);

    private void EnsureNoReparsePoints(string path, string name, string profileName, StringComparison pathComparison)
    {
        if (Directory.Exists(_romDirectory) && (File.GetAttributes(_romDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new ProfileException($"Profil '{profileName}': katalog ROM-ów jest dowiązaniem systemu plików.");

        var currentPath = path;
        while (!currentPath.Equals(_romDirectory, pathComparison))
        {
            if ((File.GetAttributes(currentPath) & FileAttributes.ReparsePoint) != 0)
                throw new ProfileException($"Profil '{profileName}': ścieżka ROM '{name}' przechodzi przez dowiązanie systemu plików.");
            currentPath = Path.GetDirectoryName(currentPath)
                ?? throw new ProfileException($"Profil '{profileName}': nieprawidłowa ścieżka ROM '{name}'.");
        }
    }

    private static Dictionary<string, string> LoadManifest(string manifestPath)
    {
        if (!File.Exists(manifestPath)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var entries = JsonSerializer.Deserialize<ManifestEntry[]>(File.ReadAllText(manifestPath), JsonOptions) ?? [];
            var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.File))
                    throw new ProfileException($"Manifest ROM-ów '{manifestPath}' zawiera wpis bez nazwy lub pliku.");
                if (!manifest.TryAdd(entry.Name, entry.File))
                    throw new ProfileException($"Manifest ROM-ów '{manifestPath}' zawiera powtórzoną nazwę '{entry.Name}'.");
            }
            return manifest;
        }
        catch (JsonException exception)
        {
            throw new ProfileException($"Nie można odczytać manifestu ROM-ów '{manifestPath}': {exception.Message}", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ProfileException($"Nie można odczytać manifestu ROM-ów '{manifestPath}': {exception.Message}", exception);
        }
    }
}
