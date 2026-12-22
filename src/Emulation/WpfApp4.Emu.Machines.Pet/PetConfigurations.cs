using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Three PET boards with RAM and ROM choices in their machine presets.</summary>
public static class PetConfigurations
{
    public static ConfigurationCatalog Catalog { get; } = CreateCatalog();

    private static ConfigurationCatalog CreateCatalog()
    {
        List<BoardSpec> boards = [];
        foreach (string key in new[] { "pet-2001", "pet-4000", "pet-8000" })
        {
            using var stream = typeof(PetConfigurations).Assembly.GetManifestResourceStream("board." + key)
                ?? throw new InvalidOperationException($"Missing PET board {key}.");
            using var reader = new StreamReader(stream);
            boards.Add(BoardCatalog.ParseBoard(reader.ReadToEnd()));
        }
        var presets = PetModel.All.Select(model => new MachineConfiguration(model.Key, model.DisplayName, model.BoardKey, [],
            RamKb: model.RamKb, BuiltIn: true, Parameters: new Dictionary<string, string> { ["romSet"] = model.RomSetId })).ToArray();
        return new("pet", boards, [], [], presets);
    }

    public static MachineConfiguration Configuration(PetModel model) => Catalog.Presets.Single(preset => preset.Id == model.Key);

    public static RomSetSpec RomSet(PetModel model) => Catalog.Board(model.BoardKey)!.RomSetList.Single(set => set.Id == model.RomSetId);
}
