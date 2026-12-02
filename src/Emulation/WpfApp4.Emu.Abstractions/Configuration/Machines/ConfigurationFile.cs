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

    private static readonly Regex Identifier = new("^[a-z0-9-]+$", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = MaxDepth,
    };

    private static readonly JsonSerializerOptions JsonIndented = new(Json) { WriteIndented = true };

    public static MachineConfiguration Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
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
        return configuration;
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
            if (!Identifier.IsMatch(identifier))
                throw new ConfigurationFileException($"Nieprawidłowy identyfikator '{identifier}': dozwolone są małe litery, cyfry i myślnik.");
        }
    }
}
