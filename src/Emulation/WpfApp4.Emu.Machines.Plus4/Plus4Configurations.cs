using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>Plus/4, C16 and C116 boards and their regional ROM sets.</summary>
public static class Plus4Configurations
{
    private static readonly RomSetSpec[] RomSets = [RomSet("pal", "plus4-kernal.318005-05.bin"),
        RomSet("ntsc", "plus4-kernal.318004-05.bin")];
    private static readonly BoardSpec[] Boards =
    [
        Board("plus4", "Plus/4", 64), Board("c16", "C16", 16), Board("c116", "C116", 16)
    ];

    public static ConfigurationCatalog Catalog { get; } = new("plus4", Boards, [], [],
    [
        Preset("plus4", "pal"), Preset("plus4", "ntsc"), Preset("c16", "pal"),
        Preset("c16", "ntsc"), Preset("c116", "pal")
    ]);

    public static MachineConfiguration For(string profileId) => Catalog.Presets.Single(item => item.Id == profileId);

    public static RomSetSpec RomSetFor(MachineConfiguration configuration) =>
        RomSets.Single(set => set.Id == configuration.Parameter("romSet"));

    private static BoardSpec Board(string key, string name, int ram) =>
        new(key, name, [], [ram], ram, [Plus4Machine.PalClockHz, Plus4Machine.NtscClockHz], Plus4Machine.PalClockHz,
            [new("romSet", "ROM", ParameterKind.RomSet, [], "pal")], RomSets);

    private static MachineConfiguration Preset(string board, string region) =>
        new MachineConfiguration(board + "-" + region, board + " · " + region.ToUpperInvariant(), board, [],
            BuiltIn: true, Parameters: new Dictionary<string, string> { ["romSet"] = region })
            .WithNumberParameter(MachineConfiguration.RamParameter, board == "plus4" ? 64 : 16)
            .WithNumberParameter(MachineConfiguration.ClockParameter, region == "pal" ? Plus4Machine.PalClockHz : Plus4Machine.NtscClockHz);

    private static RomSetSpec RomSet(string region, string kernal) => new(region, region.ToUpperInvariant(), null,
        [new("basic", ["plus4/plus4-basic.318006-01.bin"]), new("kernal", ["plus4/" + kernal])]);
}
