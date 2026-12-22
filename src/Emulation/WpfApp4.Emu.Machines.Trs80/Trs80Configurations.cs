using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Trs80;

public static class Trs80Configurations
{
    private static readonly RomSetSpec[] RomSets =
    [
        new("level2", "Level II BASIC", null, [new("system", ["trs80-model-1/trs80-level2.rom"])]),
        new("demo", "Built-in demo", null, [])
    ];

    private static readonly BoardSpec Board = new("trs80-model-1", "TRS-80 Model I", [],
        Trs80Machine.RamSizesKb, Trs80Machine.DefaultRamKb, [Trs80Machine.ClockHz], Trs80Machine.ClockHz,
        [new("romSet", "Configurator_SystemRom", ParameterKind.RomSet, [], "level2"),
         new("expansion", "Configurator_ExpansionInterface", ParameterKind.Choice,
             [new("on", "Configurator_On"), new("off", "Configurator_Off")], "on")], RomSets);

    public static ConfigurationCatalog Catalog { get; } = new("trs80", [Board], [], [],
        [.. Trs80Profile.All.Select(profile => Create(profile, Trs80Machine.DefaultRamKb, true))]);

    public static MachineConfiguration For(Trs80Profile profile, int ramKb, bool expansion) => Create(profile, ramKb, expansion);

    public static RomSetSpec RomSetFor(MachineConfiguration config) =>
        RomSets.Single(set => set.Id == config.Parameter("romSet"));

    private static MachineConfiguration Create(Trs80Profile profile, int ramKb, bool expansion) =>
        new MachineConfiguration(profile.Id, profile.DisplayName, Board.Key, [], BuiltIn: true,
            Parameters: new Dictionary<string, string> { ["romSet"] = profile.NeedsLevel2Rom ? "level2" : "demo",
                ["expansion"] = expansion ? "on" : "off" })
            .WithNumberParameter(MachineConfiguration.RamParameter, ramKb).WithNumberParameter(MachineConfiguration.ClockParameter, Trs80Machine.ClockHz);
}
