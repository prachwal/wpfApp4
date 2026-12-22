using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>PET and SuperPET boards with RAM, ROM and startup processor presets.</summary>
public static class PetConfigurations
{
    public static ConfigurationCatalog Catalog { get; } = CreateCatalog();

    private static ConfigurationCatalog CreateCatalog()
    {
        List<BoardSpec> boards = [];
        foreach (string key in new[] { "pet-2001", "pet-4000", "pet-8000", "superpet-sp9000" })
        {
            using var stream = typeof(PetConfigurations).Assembly.GetManifestResourceStream("board." + key)
                ?? throw new InvalidOperationException($"Missing PET board {key}.");
            using var reader = new StreamReader(stream);
            boards.Add(BoardCatalog.ParseBoard(reader.ReadToEnd()));
        }
        List<MachineConfiguration> presets = [.. PetModel.All.Select(model => new MachineConfiguration(model.Key, model.DisplayName, model.BoardKey, [],
            BuiltIn: true, Parameters: new Dictionary<string, string> { ["romSet"] = model.RomSetId })
            .WithNumberParameter(MachineConfiguration.RamParameter, model.RamKb))];
        foreach (string cpu in new[] { "6809", "6502" })
            presets.Add(new MachineConfiguration("superpet-" + cpu, "SuperPET SP9000 · " + cpu, "superpet-sp9000", [], BuiltIn: true,
                Parameters: new Dictionary<string, string> { ["romSet"] = "waterloo", ["startupCpu"] = cpu }).WithNumberParameter(MachineConfiguration.RamParameter, 32));
        return new("pet", boards, [], [], presets);
    }

    public static MachineConfiguration Configuration(PetModel model) => Catalog.Presets.Single(preset => preset.Id == model.Key);

    public static RomSetSpec RomSet(PetModel model) => Catalog.Board(model.BoardKey)!.RomSetList.Single(set => set.Id == model.RomSetId);

    public static MachineConfiguration ForProfile(string profileId) => Catalog.Presets.Single(preset => preset.Id == profileId);

    public static RomSetSpec RomSet(MachineConfiguration configuration) => Catalog.Board(configuration.BoardKey)!.RomSetList
        .Single(set => set.Id == configuration.Parameter("romSet"));
}
