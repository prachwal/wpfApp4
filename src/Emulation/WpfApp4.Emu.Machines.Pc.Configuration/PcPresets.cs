using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc.Configuration;

/// <summary>
/// Wbudowane presety PC: 18 plików <c>Presets/*.json</c> (schema 2, skopiowane z wpf-app bez zmian) jako zasoby osadzone.
/// Nazwa w UI to klucz resx <c>PcPreset_&lt;id&gt;</c>; pole <c>name</c> zostaje dla zgodności.
/// </summary>
public static class PcPresets
{
    private static readonly Lazy<List<MachineConfiguration>> Loaded = new(Load);

    public static IReadOnlyList<MachineConfiguration> All => Loaded.Value;

    /// <summary>Presety płyt podanej rodziny (kolejność nazw plików).</summary>
    public static IReadOnlyList<MachineConfiguration> For(IEnumerable<BoardSpec> boards)
    {
        var keys = boards.Select(board => board.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. All.Where(preset => keys.Contains(preset.BoardKey))];
    }

    private static List<MachineConfiguration> Load()
    {
        var assembly = typeof(PcPresets).Assembly;
        var presets = new List<MachineConfiguration>();
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Brak zasobu presetu '{name}'.");
            using var reader = new StreamReader(stream);
            presets.Add(ConfigurationFile.Parse(reader.ReadToEnd()) with { BuiltIn = true });
        }
        return presets;
    }
}
