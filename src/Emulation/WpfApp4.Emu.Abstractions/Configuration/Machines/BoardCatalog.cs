using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Katalog płyt i odczyt sekcji board profilu JSON.</summary>
public sealed class BoardCatalog(IReadOnlyList<BoardSpec> boards) : IBoardCatalog
{
    private sealed record BoardDocument(BoardSpec Board);

    private static readonly JsonSerializerOptions Json = CreateOptions();

    public IReadOnlyList<BoardSpec> All { get; } = boards;

    public BoardSpec? Find(string key) => All.FirstOrDefault(board => string.Equals(board.Key, key, StringComparison.OrdinalIgnoreCase));

    public static BoardSpec ParseBoard(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetByteCount(json) > ConfigurationFile.MaxBytes)
            throw new ConfigurationFileException("Definicja płyty jest za duża.");
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                MaxDepth = ConfigurationFile.MaxDepth,
                AllowDuplicateProperties = false
            });
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("board", out var section))
                throw new ConfigurationFileException("Brak sekcji board.");
            var board = section.Deserialize<BoardSpec>(Json) ?? throw new ConfigurationFileException("Pusta sekcja board.");
            CheckBoard(board);
            return board;
        }
        catch (JsonException exception)
        {
            throw new ConfigurationFileException("Niepoprawna sekcja board.", exception);
        }
    }

    public static string SerializeBoard(BoardSpec board)
    {
        ArgumentNullException.ThrowIfNull(board);
        CheckBoard(board);
        return JsonSerializer.Serialize(new BoardDocument(board), Json);
    }

    private static void CheckBoard(BoardSpec board)
    {
        if (string.IsNullOrWhiteSpace(board.Key) || string.IsNullOrWhiteSpace(board.DisplayName)
            || board.Slots is null || board.RamKb is null || board.ClocksHz is null)
            throw new ConfigurationFileException("Niekompletna definicja płyty.");

        var sets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in board.RomSetList)
        {
            if (set is null || string.IsNullOrWhiteSpace(set.Id) || !sets.Add(set.Id) || set.Files is null || set.Files.Count == 0)
                throw new ConfigurationFileException("Niepoprawny zestaw ROM.");
            var roles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in set.Files)
            {
                if (file is null || string.IsNullOrWhiteSpace(file.Role) || !roles.Add(file.Role) || file.Paths is null
                    || file.Paths.Count == 0 || file.Paths.Any(path => !IsRelativePath(path)))
                    throw new ConfigurationFileException("Niepoprawna rola lub ścieżka ROM.");
            }
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in board.ParameterList)
        {
            if (parameter is null || string.IsNullOrWhiteSpace(parameter.Key) || !keys.Add(parameter.Key) || parameter.Options is null
                || parameter.Options.Any(option => option is null || option.Value is null)
                || parameter.Options.Select(option => option.Value).Distinct(StringComparer.Ordinal).Count() != parameter.Options.Count)
                throw new ConfigurationFileException("Niepoprawny parametr płyty.");
            if (parameter.Kind == ParameterKind.RomSet
                ? !sets.Contains(parameter.Default) || parameter.Options.Any(option => !sets.Contains(option.Value))
                : !BoardParameters.Accepts(board, parameter, parameter.Default))
                throw new ConfigurationFileException("Niepoprawna wartość domyślna parametru płyty.");
        }
        if (board.ParameterList.Any(parameter => parameter.DependsOn is { } key && !keys.Contains(key)))
            throw new ConfigurationFileException("Nieznana zależność parametru płyty.");
    }

    private static bool IsRelativePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && !path.StartsWith('/') && !path.StartsWith('\\')
        && !(path.Length > 1 && path[1] == ':') && !path.Split('/', '\\').Contains("..");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            IgnoreReadOnlyProperties = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            MaxDepth = ConfigurationFile.MaxDepth,
            AllowDuplicateProperties = false
        };
        options.Converters.Add(new JsonStringEnumConverter<ParameterKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<SlotBus>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }
}
