using System.IO;
using Microsoft.Extensions.Configuration;

namespace WpfApp4.Services;

/// <summary>Resolves optional Emulation ROM paths before the machine's normal local lookup.</summary>
public static class ConfiguredRomPaths
{
    public static Func<string, string?> CreateFinder(IConfiguration configuration,
        IReadOnlyDictionary<string, string> options, Func<string, string?> fallback)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string directory = configuration["Emulation:RomDirectory"] ?? "roms";
        return file =>
        {
            if (options.TryGetValue(file, out string? option) && configuration["Emulation:" + option] is { Length: > 0 } path)
            {
                if (!Path.IsPathRooted(path))
                {
                    string root = FindDirectory(directory);
                    path = Path.Combine(root, path);
                }

                if (File.Exists(path)) return path;
            }

            return fallback(file);
        };
    }

    private static string FindDirectory(string directory)
    {
        if (Path.IsPathRooted(directory)) return directory;
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (DirectoryInfo? current = new(start); current is not null; current = current.Parent)
            {
                string candidate = Path.Combine(current.FullName, directory);
                if (Directory.Exists(candidate)) return candidate;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, directory);
    }
}
