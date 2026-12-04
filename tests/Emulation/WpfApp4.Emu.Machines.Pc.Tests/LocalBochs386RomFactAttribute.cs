namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Skips the test without the local Bochs legacy BIOS (roms/ibm-pc-386/BIOS-bochs-legacy.bin, 64 KiB, CRC32 EF444214); ROMs never go into the repository.</summary>
public sealed class LocalBochs386RomFactAttribute : FactAttribute
{
    public const string FileName = "BIOS-bochs-legacy.bin";

    public LocalBochs386RomFactAttribute()
    {
        Path = Find();
        if (Path is null) Skip = "Missing local ROM: roms/ibm-pc-386/" + FileName;
    }

    public static string? Path { get; private set; }

    private static string? Find()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = System.IO.Path.Combine(directory.FullName, "roms", "ibm-pc-386", FileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
