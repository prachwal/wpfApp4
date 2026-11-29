namespace WpfApp4.Emu.Machines.Plus4.Tests;

/// <summary>Test na prawdziwych ROM-ach z roms/plus4 i opcjonalnych plikach z lokalnych kolekcji; pomijany, gdy czegoś brak.</summary>
public sealed class Plus4RomFactAttribute : FactAttribute
{
    public Plus4RomFactAttribute(params string[] files) => Skip = Plus4TestFiles.SkipReason(files);
}

public sealed class Plus4RomTheoryAttribute : TheoryAttribute
{
    public Plus4RomTheoryAttribute(params string[] files) => Skip = Plus4TestFiles.SkipReason(files);
}

internal static class Plus4TestFiles
{
    private static readonly string[] Collections = [@"E:\emulators\personal-005\roms\c16", @"E:\emulators\personal-004\roms\plus4"];

    public static string? RomDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "roms", "plus4");
            if (File.Exists(Path.Combine(candidate, "plus4-kernal.318005-05.bin"))
                && File.Exists(Path.Combine(candidate, "plus4-basic.318006-01.bin"))
                && File.Exists(Path.Combine(candidate, "plus4-3plus1-lo.317053-01.bin"))
                && File.Exists(Path.Combine(candidate, "plus4-3plus1-hi.317054-01.bin"))) return candidate;
        }
        return null;
    }

    public static string? Find(string name) => Collections.Where(Directory.Exists)
        .SelectMany(root => Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)).FirstOrDefault();

    public static string? SkipReason(string[] files)
    {
        if (RomDirectory() is null) return "Brak ROM-ów Plus/4 (BASIC, KERNAL PAL, 3+1) w roms/plus4.";
        var missing = files.Where(file => Find(file) is null).ToArray();
        return missing.Length == 0 ? null : $"Brak lokalnych plików testowych: {string.Join(", ", missing)}.";
    }
}
