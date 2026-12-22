using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>VIC-20 board, regional ROMs and the four independently fitted RAM blocks.</summary>
public static class Vic20Configurations
{
    private static readonly BoardSpec Board = new("vic20", "VIC-20", [], [5], 5,
        [Vic20Machine.PalClockHz, Vic20Machine.NtscClockHz], Vic20Machine.PalClockHz,
        [
            new("romSet", "ROM", ParameterKind.RomSet, [], "pal"),
            new("ramBlocks", "Configurator_RamBlocks", ParameterKind.Choice,
                [.. Enumerable.Range(0, 16).Select(value => new ParameterOption(value.ToString(CultureInfo.InvariantCulture), value.ToString(CultureInfo.InvariantCulture)))], "0")
        ],
        [RomSet("pal", "vic20-kernal.901486-07.bin"), RomSet("ntsc", "vic20-kernal.901486-06.bin")]);

    public static ConfigurationCatalog Catalog { get; } = new("vic20", [Board], [], [],
        [Create("pal", 0), Create("ntsc", 0)]);

    public static MachineConfiguration For(string region, int blocks)
    {
        var preset = Catalog.Presets.Single(item => item.Id == region);
        return preset with { Parameters = new Dictionary<string, string>(preset.Parameters ?? new Dictionary<string, string>())
        {
            ["romSet"] = region, ["ramBlocks"] = blocks.ToString(CultureInfo.InvariantCulture)
        }};
    }

    public static RomSetSpec RomSetFor(MachineConfiguration configuration) =>
        Board.RomSetList.Single(set => set.Id == configuration.Parameter("romSet"));

    public static Vic20RamBlocks RamBlocksFor(MachineConfiguration configuration) =>
        (Vic20RamBlocks)int.Parse(configuration.Parameter("ramBlocks", "0")!, CultureInfo.InvariantCulture);

    private static MachineConfiguration Create(string region, int blocks) =>
        new MachineConfiguration(region, "VIC-20 " + region.ToUpperInvariant(), Board.Key, [], BuiltIn: true,
            Parameters: new Dictionary<string, string> { ["romSet"] = region, ["ramBlocks"] = blocks.ToString(CultureInfo.InvariantCulture) })
            .WithNumberParameter(MachineConfiguration.RamParameter, 5)
            .WithNumberParameter(MachineConfiguration.ClockParameter, region == "pal" ? Vic20Machine.PalClockHz : Vic20Machine.NtscClockHz);

    private static RomSetSpec RomSet(string region, string kernal) => new(region, region.ToUpperInvariant(), null,
        [new("basic", ["vic20/vic20-basic.901486-01.bin"]), new("kernal", ["vic20/" + kernal]),
         new("characters", ["vic20/vic20-characters.901460-03.bin"])]);
}
