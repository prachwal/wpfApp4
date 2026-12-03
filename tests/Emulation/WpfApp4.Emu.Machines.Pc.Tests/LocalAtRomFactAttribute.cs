namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Pomija test, dopóki pliki ROM AT nie leżą w lokalnym, ignorowanym przez git katalogu <c>roms/ibm-pc-at-5170</c>.
/// ROM-ów nie dołącza się do repozytorium.
/// </summary>
public sealed class LocalAtRomFactAttribute : FactAttribute
{
    public LocalAtRomFactAttribute(params string[] files)
    {
        string[] missing = [.. files.Where(file => LocalAtRoms.Find(file) is null)];
        if (missing.Length > 0)
        {
            Skip = "Brak lokalnego ROM-u: roms/ibm-pc-at-5170/" + string.Join(", ", missing);
        }
    }
}

internal static class LocalAtRoms
{
    public static string? Find(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "ibm-pc-at-5170", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>Pomija test bez lokalnego ROM-u karty EGA (roms/ibm-ega/ibm-ega-option.rom); ROM-ów nie dołącza się do repozytorium.</summary>
public sealed class LocalEgaRomFactAttribute : FactAttribute
{
    public LocalEgaRomFactAttribute()
    {
        Path = FindEgaRom();
        if (Path is null)
        {
            Skip = "Brak lokalnego ROM-u: roms/ibm-ega/ibm-ega-option.rom";
        }
    }

    /// <summary>Ścieżka znalezionego ROM-u EGA (null, gdy go nie ma).</summary>
    public static string? Path { get; private set; }

    private static string? FindEgaRom()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = System.IO.Path.Combine(directory.FullName, "roms", "ibm-ega", "ibm-ega-option.rom");
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
