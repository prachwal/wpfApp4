namespace WpfApp4.Emu.Runtime.Profiles;

/// <summary>Rozwiązuje profile maszyn przechowywane jako &lt;katalog maszyn&gt;/&lt;id&gt;/machine.json w katalogach domen.</summary>
public static class MachineProfilePaths
{
    public static string Resolve(string directory, string key) =>
        TryResolve(directory, key) ?? throw new FileNotFoundException($"Nie znaleziono profilu maszyny '{key}' w '{directory}'.");

    public static string? TryResolve(string directory, string key)
    {
        if (!Directory.Exists(directory)) return null;
        foreach (var domain in Directory.GetDirectories(directory).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(Path.GetFileName(domain), "configurations", StringComparison.OrdinalIgnoreCase)) continue;
            var path = Path.Combine(domain, key, "machine.json");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static IReadOnlyList<string> Enumerate(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        return Directory.GetDirectories(directory)
            .Where(domain => !string.Equals(Path.GetFileName(domain), "configurations", StringComparison.OrdinalIgnoreCase))
            .SelectMany(domain => Directory.GetDirectories(domain))
            .Select(machine => Path.Combine(machine, "machine.json"))
            .Where(File.Exists)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
