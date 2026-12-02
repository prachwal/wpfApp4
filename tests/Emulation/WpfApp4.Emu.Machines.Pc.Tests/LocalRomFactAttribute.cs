namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Pomija test, dopóki pliki ROM nie leżą w lokalnym, ignorowanym przez git katalogu <c>roms/ibm-pc-5150</c>.
/// ROM-ów nie dołącza się do repozytorium.
/// </summary>
public sealed class LocalRomFactAttribute : FactAttribute
{
    public LocalRomFactAttribute(params string[] files)
    {
        string[] missing = [.. files.Where(file => LocalRoms.Find(file) is null)];
        if (missing.Length > 0)
        {
            Skip = "Brak lokalnego ROM-u: roms/ibm-pc-5150/" + string.Join(", ", missing);
        }
    }
}

internal static class LocalRoms
{
    public static string? Find(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "ibm-pc-5150", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
