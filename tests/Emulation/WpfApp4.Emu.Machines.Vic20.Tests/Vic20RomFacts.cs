namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>Test na prawdziwych ROM-ach z roms/vic20 i opcjonalnych plikach z lokalnych kolekcji; pomijany, gdy czegoś brak.</summary>
public sealed class Vic20RomFactAttribute : FactAttribute
{
    public Vic20RomFactAttribute(params string[] files) => Skip = Vic20TestFiles.SkipReason(files);
}

public sealed class Vic20RomTheoryAttribute : TheoryAttribute
{
    public Vic20RomTheoryAttribute(params string[] files) => Skip = Vic20TestFiles.SkipReason(files);
}

internal static class Vic20TestFiles
{
    private static readonly string[] Collections = [@"E:\emulators\personal-004\roms\vic20", @"E:\emulators\personal-005\roms\vic20"];

    public static string? Find(string name) => Collections.Where(Directory.Exists)
        .SelectMany(root => Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)).FirstOrDefault();

    public static string? SkipReason(string[] files)
    {
        if (Vic20MachineTests.RomDirectory() is null) return "Brak ROM-ów VIC-20 (BASIC, KERNAL PAL, znaki) w roms/vic20.";
        var missing = files.Where(file => Find(file) is null).ToArray();
        return missing.Length == 0 ? null : $"Brak lokalnych plików testowych: {string.Join(", ", missing)}.";
    }
}
