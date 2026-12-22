using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Apple1;

public static class Apple1Configurations
{
    private static readonly RomSetSpec[] RomSets =
    [
        new("woz", "Woz Monitor", null, [new("monitor", ["apple1/apple1-woz.rom"])]),
        new("basic", "Integer BASIC", null, [new("monitor", ["apple1/apple1-woz.rom"]), new("basic", ["apple1/apple1-integer-basic.rom"])]),
        new("minimonitor", "MiniMonitor", null, []),
        new("krusader", "Krusader", null, [new("monitor", ["apple1/apple1-krusader.rom"])])
    ];

    private static readonly BoardSpec Board = new("apple1", "Apple I", [], Apple1Machine.RamSizesKb,
        Apple1Machine.DefaultRamKb, [Apple1Machine.ClockHz], Apple1Machine.ClockHz,
        [new("romSet", "Configurator_Firmware", ParameterKind.RomSet, [], "woz")], RomSets);

    public static ConfigurationCatalog Catalog { get; } = new("apple1", [Board], [], [],
        [.. Apple1Profile.All.Select(profile => Create(profile, Apple1Machine.DefaultRamKb))]);

    public static MachineConfiguration For(Apple1Profile profile, int ramKb) => Create(profile, ramKb);

    public static RomSetSpec RomSetFor(MachineConfiguration configuration) =>
        RomSets.Single(set => set.Id == configuration.Parameter("romSet"));

    private static MachineConfiguration Create(Apple1Profile profile, int ramKb) =>
        new MachineConfiguration(profile.Id, profile.DisplayName, Board.Key, [], BuiltIn: true,
            Parameters: new Dictionary<string, string> { ["romSet"] = profile.Firmware switch
            {
                Apple1FirmwareKind.Woz => "woz", Apple1FirmwareKind.WozBasic => "basic",
                Apple1FirmwareKind.MiniMonitor => "minimonitor", Apple1FirmwareKind.Krusader => "krusader",
                _ => throw new ArgumentOutOfRangeException(nameof(profile))
            }}).WithNumberParameter(MachineConfiguration.RamParameter, ramKb)
                .WithNumberParameter(MachineConfiguration.ClockParameter, Apple1Machine.ClockHz);
}
