using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Board definition and presets used by the C64 host.</summary>
public static class C64Configurations
{
    public static ConfigurationCatalog Catalog { get; } = CreateCatalog();

    private static ConfigurationCatalog CreateCatalog()
    {
        using var stream = typeof(C64Configurations).Assembly.GetManifestResourceStream("board.c64")
            ?? throw new InvalidOperationException("Missing C64 board definition.");
        using var reader = new StreamReader(stream);
        var board = BoardCatalog.ParseBoard(reader.ReadToEnd());
        List<MachineConfiguration> presets = [];
        foreach (string region in new[] { "pal", "ntsc" })
        foreach (string rom in new[] { "original", "open" })
            presets.Add(new($"c64-{region}-{rom}", $"C64 {region.ToUpperInvariant()} {rom}", board.Key, [],
                BuiltIn: true, Parameters: new Dictionary<string, string>
                {
                    ["romSet"] = rom, ["region"] = region, ["sid"] = region == "pal" ? "6581" : "8580"
                }));
        return new("c64", [board], [], [], presets);
    }
}

/// <summary>Loads all three roles from the selected set only. No ROM bytes are bundled.</summary>
public sealed class C64RomProvider(string romDirectory)
{
    private readonly RomSetCatalog _romSets = new(C64Configurations.Catalog, romDirectory);
    private readonly ConfigurationValidator _validator = new(C64Configurations.Catalog);

    public C64RomSet Load(string id)
    {
        var configuration = new MachineConfiguration("c64", "C64", "c64", [],
            Parameters: new Dictionary<string, string> { ["romSet"] = id });
        var validation = _validator.ValidateForStart(configuration, _romSets);
        if (!validation.IsValid)
            throw new InvalidOperationException($"C64 ROM set '{id}' is unavailable: {string.Join(", ", validation.Issues.SelectMany(issue => issue.Args))}.");

        var spec = _romSets.Check("c64", id)!.Spec;
        byte[] Read(string role, int size)
        {
            var file = spec.Files.Single(item => item.Role == role);
            var path = file.Paths.Select(path => ConfigurationFile.ResolveBios(romDirectory, path)).First(File.Exists);
            if (new FileInfo(path).Length != size)
                throw new InvalidOperationException($"C64 {role} ROM must be {size} bytes.");
            return File.ReadAllBytes(path);
        }

        var roms = new C64RomSet(Read("basic", C64RomSet.BasicSize), Read("kernal", C64RomSet.KernalSize), Read("chargen", C64RomSet.ChargenSize));
        roms.Validate();
        return roms;
    }

    public bool CanLoad(string id)
    {
        try { _ = Load(id); return true; }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
