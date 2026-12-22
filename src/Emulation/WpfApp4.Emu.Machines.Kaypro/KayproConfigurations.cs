using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Kaypro;

public static class KayproConfigurations
{
    private static readonly RomSetSpec[] RomSets =
    [
        new("builtin", "Built-in boot ROM", null, []),
        new("149c", "81-149C", null, [new("boot", ["kaypro/kaypro-81-149c.bin", "kaypro-ii/kaypro-81-149c.bin"])]),
        new("232", "81-232", null, [new("boot", ["kaypro/kaypro-81-232.bin", "kaypro-ii/kaypro-81-232.bin"])])
    ];

    private static readonly BoardSpec[] Boards = [Board("kaypro-ii", "Kaypro II", RomSets[1]), Board("kaypro-4", "Kaypro 4", RomSets[2])];

    public static ConfigurationCatalog Catalog { get; } = new("kaypro", Boards, [], [],
    [
        Preset(KayproProfile.Kaypro2Builtin, "kaypro-ii", "builtin"),
        Preset(KayproProfile.Kaypro2Rom, "kaypro-ii", "149c"),
        Preset(KayproProfile.Kaypro4Rom, "kaypro-4", "232")
    ]);

    public static MachineConfiguration For(KayproProfile profile) => Catalog.Presets.Single(p => p.Id == profile.Id);

    public static RomSetSpec RomSetFor(MachineConfiguration config) =>
        RomSets.Single(set => set.Id == config.Parameter("romSet"));

    private static BoardSpec Board(string key, string name, RomSetSpec rom) => new(key, name, [], [64], 64,
        [KayproProfile.DefaultClockHz], KayproProfile.DefaultClockHz,
        [new("romSet", "Configurator_BootRom", ParameterKind.RomSet, [], key == "kaypro-ii" ? "builtin" : rom.Id)],
        key == "kaypro-ii" ? [RomSets[0], rom] : [rom]);

    private static MachineConfiguration Preset(KayproProfile profile, string board, string rom) =>
        new MachineConfiguration(profile.Id, profile.DisplayName, board, [], BuiltIn: true,
            Parameters: new Dictionary<string, string> { ["romSet"] = rom })
            .WithNumberParameter(MachineConfiguration.RamParameter, 64).WithNumberParameter(MachineConfiguration.ClockParameter, profile.ClockHz);
}
