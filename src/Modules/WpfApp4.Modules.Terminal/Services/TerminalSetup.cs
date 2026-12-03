using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfApp4.Modules.Terminal.Services;

/// <summary>The SET-UP choices that survive a restart (NVR-like: written when saved, read at start).</summary>
public sealed record TerminalSetup(
    int Columns = 80,
    bool UnderlineCursor = false,
    bool ReverseScreen = false,
    bool BackspaceSendsDelete = true,
    bool NewLine = false);

/// <summary>Reads and writes <see cref="TerminalSetup"/> as a small JSON file next to the user settings.</summary>
public sealed class TerminalSetupStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string Path { get; } = path;

    /// <summary>Missing or damaged files give the factory setup; a column count other than 80 or 132 is replaced by 80.</summary>
    public TerminalSetup Load()
    {
        if (!File.Exists(Path))
        {
            return new TerminalSetup();
        }

        try
        {
            TerminalSetup? stored = JsonSerializer.Deserialize<TerminalSetup>(File.ReadAllText(Path), Options);
            return stored is null ? new TerminalSetup() : stored with { Columns = stored.Columns is 132 ? 132 : 80 };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new TerminalSetup();
        }
    }

    public void Save(TerminalSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        string? directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(Path, JsonSerializer.Serialize(setup, Options));
    }
}
