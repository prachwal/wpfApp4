using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Błąd pliku konfiguracji; komunikat jest czytelny dla użytkownika.</summary>
public sealed class ConfigurationFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Format pliku konfiguracji: <see cref="MachineConfiguration"/> w camelCase, <c>schema</c> zawsze <see cref="Schema"/> przy zapisie.
/// Dane niezaufane: plik większy niż 1 MiB, zagnieżdżenie głębsze niż 16 i identyfikatory spoza <c>[a-z0-9-]</c> są odrzucane.
/// Schemat 1 z wpf-app nie jest migrowany (D3): plik trzeba otworzyć i zapisać w wpf-app.
/// </summary>
public static class ConfigurationFile
{
    public const int Schema = 2;

    public const int MaxBytes = 1024 * 1024;

    public const int MaxDepth = 16;

    /// <summary>Limity danych niezaufanych (T17.11): karty, wpisy Parameters/Settings/Attachments, długość id i ścieżki.</summary>
    public const int MaxCards = 32;

    public const int MaxEntries = 64;

    public const int MaxIdLength = 64;

    public const int MaxPathLength = 260;

    /// <summary>Ustawienia urządzeń i pola, których wartość jest ścieżką w katalogu użytkownika: bez ścieżek bezwzględnych i bez "..".</summary>
    private static readonly string[] PathKeys = ["image", "path", "output", "host"];

    /// <summary>Parametr płyty ze ścieżką względem katalogu <c>roms</c> (zob. <see cref="ResolveBios"/>).</summary>
    public const string BiosParameter = "bios";

    private static readonly Regex Identifier = new(@"^[a-z0-9-]+\z", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = MaxDepth,
        AllowDuplicateProperties = false,
    };

    private static readonly JsonSerializerOptions JsonIndented = new(Json) { WriteIndented = true };

    public static MachineConfiguration Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        json = json.TrimStart('\uFEFF');
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new ConfigurationFileException($"Plik konfiguracji jest za duży (limit {MaxBytes / 1024} KiB).");
        if (string.IsNullOrWhiteSpace(json)) throw new ConfigurationFileException("Plik konfiguracji jest pusty.");

        MachineConfiguration? configuration;
        try
        {
            configuration = JsonSerializer.Deserialize<MachineConfiguration>(json, Json);
        }
        catch (JsonException exception)
        {
            throw new ConfigurationFileException($"Plik konfiguracji jest uszkodzony (niepoprawny JSON): {exception.Message}", exception);
        }
        if (configuration is null) throw new ConfigurationFileException("Plik konfiguracji jest pusty.");

        if (configuration.Schema is null or 1)
            throw new ConfigurationFileException("Plik ma schemat 1 (albo brak pola schema): schemat 1 nieobsługiwany; otwórz i zapisz go w wpf-app.");
        if (configuration.Schema > Schema)
            throw new ConfigurationFileException($"Plik z nowszej wersji (schema {configuration.Schema}); ta wersja obsługuje schemat {Schema}.");

        var missing = new List<string>();
        if (configuration.Id is null) missing.Add("id");
        if (configuration.Name is null) missing.Add("name");
        if (configuration.BoardKey is null) missing.Add("boardKey");
        if (configuration.Components is null) missing.Add("components");
        if (missing.Count > 0) throw new ConfigurationFileException($"Brak wymaganego pola: {string.Join(", ", missing)}.");
        if (configuration.Components!.Any(placed => placed?.ComponentId is null))
            throw new ConfigurationFileException("Brak wymaganego pola: components[].componentId.");

        CheckIdentifiers(configuration);
        CheckLimits(configuration);
        return configuration;
    }

    /// <summary>
    /// Czyta plik z dysku jako dane niezaufane: rozmiar sprawdzany przez <see cref="FileInfo"/> PRZED odczytem, odczyt strumieniem z limitem,
    /// odmowa dla urządzeń i nazw zarezerwowanych. Każdy błąd wejścia-wyjścia (np. plik zablokowany) to <see cref="ConfigurationFileException"/>.
    /// </summary>
    public static MachineConfiguration Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (IsSpecialName(path)) throw new ConfigurationFileException($"Nie można otworzyć '{path}': to nazwa urządzenia, nie plik.");
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new ConfigurationFileException($"Nie znaleziono pliku '{path}'.");
            if (info.Length > MaxBytes) throw new ConfigurationFileException($"Plik konfiguracji jest za duży (limit {MaxBytes / 1024} KiB).");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[MaxBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
            if (total > MaxBytes) throw new ConfigurationFileException($"Plik konfiguracji jest za duży (limit {MaxBytes / 1024} KiB).");
            return Parse(Encoding.UTF8.GetString(buffer, 0, total));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new ConfigurationFileException($"Nie można odczytać pliku '{path}': {exception.Message}", exception);
        }
    }

    /// <summary>Poprawny identyfikator: <c>[a-z0-9-]</c>, do <see cref="MaxIdLength"/> znaków.</summary>
    public static bool IsValidIdentifier(string? value) => value is { Length: > 0 and <= MaxIdLength } && Identifier.IsMatch(value);

    /// <summary>
    /// Ścieżka BIOS-u z parametru <c>bios</c>: musi zostać w <paramref name="romDirectory"/> (porównanie po <see cref="Path.GetFullPath(string)"/>,
    /// a istniejący plik będący dowiązaniem nie może wskazywać poza ten katalog). Zwraca pełną ścieżkę.
    /// </summary>
    public static string ResolveBios(string romDirectory, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(romDirectory);
        CheckRelativePath(BiosParameter, value);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(romDirectory)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, value));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new ConfigurationFileException($"Parametr bios '{value}' wychodzi poza katalog roms.");
        if (File.Exists(full) && File.ResolveLinkTarget(full, returnFinalTarget: true) is { } target
            && !Path.GetFullPath(target.FullName).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new ConfigurationFileException($"Parametr bios '{value}' jest dowiązaniem poza katalog roms.");
        return full;
    }

    private static bool IsSpecialName(string path)
    {
        if (path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return true;
        var name = Path.GetFileNameWithoutExtension(path).TrimEnd(' ', '.');
        return name.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && char.IsAsciiDigit(name[3]));
    }

    private static void CheckRelativePath(string field, string value)
    {
        if (value.Length > MaxPathLength)
            throw new ConfigurationFileException($"Pole '{field}' jest za długie (limit {MaxPathLength} znaków).");
        if (Path.IsPathRooted(value) || value.StartsWith('/') || value.StartsWith('\\') || (value.Length > 1 && value[1] == ':'))
            throw new ConfigurationFileException($"Pole '{field}': ścieżka bezwzględna '{value}' jest niedozwolona w pliku.");
        if (value.Split('/', '\\').Any(part => part == ".."))
            throw new ConfigurationFileException($"Pole '{field}': ścieżka z '..' jest niedozwolona w pliku.");
    }

    private static void CheckEntries(string field, IReadOnlyDictionary<string, string>? entries)
    {
        if (entries is null) return;
        if (entries.Count > MaxEntries) throw new ConfigurationFileException($"Pole '{field}' ma za dużo wpisów (limit {MaxEntries}).");
        foreach (var (key, value) in entries)
        {
            if (key.Length > MaxIdLength) throw new ConfigurationFileException($"Pole '{field}': klucz jest za długi (limit {MaxIdLength} znaków).");
            if (value is null) throw new ConfigurationFileException($"Pole '{field}': brak wartości dla '{key}'.");
            if (value.Length > MaxPathLength) throw new ConfigurationFileException($"Pole '{field}.{key}' jest za długie (limit {MaxPathLength} znaków).");
            if (PathKeys.Contains(key, StringComparer.OrdinalIgnoreCase) || key.Equals(BiosParameter, StringComparison.OrdinalIgnoreCase))
                CheckRelativePath($"{field}.{key}", value);
        }
    }

    private static void CheckLimits(MachineConfiguration configuration)
    {
        if (configuration.Components.Count > MaxCards)
            throw new ConfigurationFileException($"Za dużo kart w konfiguracji (limit {MaxCards}).");
        if (configuration.Id!.Length > MaxIdLength) throw new ConfigurationFileException($"Identyfikator jest za długi (limit {MaxIdLength} znaków).");
        if (configuration.HardDiskImage is { } disk) CheckRelativePath("hardDiskImage", disk);
        if (configuration.FloppyAImage is { } floppy) CheckRelativePath("floppyAImage", floppy);
        CheckEntries("parameters", configuration.Parameters);
        foreach (var placed in configuration.Components)
        {
            CheckEntries("components[].settings", placed.Settings);
            if (placed.Attachments is null) continue;
            if (placed.Attachments.Count > MaxEntries) throw new ConfigurationFileException($"Pole 'attachments' ma za dużo wpisów (limit {MaxEntries}).");
            foreach (var attached in placed.Attachments.Values) CheckEntries("attachments[].settings", attached.Settings);
        }
    }

    /// <summary>JSON pliku (camelCase). <paramref name="indented"/> dla czytelnego zapisu ręcznego.</summary>
    public static string Serialize(MachineConfiguration configuration, bool indented = false)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return JsonSerializer.Serialize(configuration with { BuiltIn = false, Schema = Schema }, indented ? JsonIndented : Json);
    }

    /// <summary>Zapis atomowy: najpierw plik .tmp obok celu, potem przeniesienie. Tworzy katalog, gdy go brak.</summary>
    public static void Write(string path, MachineConfiguration configuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(configuration);
        var temporary = path + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, Serialize(configuration, indented: true), Encoding.UTF8);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationFileException($"Nie można zapisać pliku '{path}': {exception.Message}", exception);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void CheckIdentifiers(MachineConfiguration configuration)
    {
        var identifiers = new List<string> { configuration.Id!, configuration.BoardKey! };
        foreach (var placed in configuration.Components)
        {
            identifiers.Add(placed.ComponentId);
            if (placed.SlotId is { } slot) identifiers.Add(slot);
            foreach (var attached in placed.Attachments?.Values ?? [])
                identifiers.Add(attached?.AttachmentId ?? throw new ConfigurationFileException("Brak wymaganego pola: attachments[].attachmentId."));
        }
        foreach (var identifier in identifiers)
        {
            if (identifier.Length > MaxIdLength)
                throw new ConfigurationFileException($"Identyfikator jest za długi (limit {MaxIdLength} znaków).");
            if (!Identifier.IsMatch(identifier))
                throw new ConfigurationFileException($"Nieprawidłowy identyfikator '{identifier}': dozwolone są małe litery, cyfry i myślnik.");
        }
    }
}
