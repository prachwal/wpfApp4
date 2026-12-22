using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Console6502;

public static class Console6502Configurations
{
    private static readonly BoardSpec Board = new("console6502", "6502 Console", [], [32], 32,
        [1_000_000, 2_000_000, 4_000_000], Console6502Machine.DefaultClockHz);

    public static ConfigurationCatalog Catalog { get; } = new("console6502", [Board], [], [],
        [.. Console6502Profile.All.Select(profile => new MachineConfiguration(profile.Id, profile.DisplayName,
            Board.Key, [], BuiltIn: true)
            .WithNumberParameter(MachineConfiguration.RamParameter, 32).WithNumberParameter(MachineConfiguration.ClockParameter, profile.ClockHz))]);

    public static MachineConfiguration For(Console6502Profile profile) =>
        Catalog.Presets.Single(preset => preset.Id == profile.Id);
}
