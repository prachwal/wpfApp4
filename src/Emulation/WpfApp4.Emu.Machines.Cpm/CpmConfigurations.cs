using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Cpm;

/// <summary>CP/M-lite uses a host BDOS and has no firmware ROM.</summary>
public static class CpmConfigurations
{
    private static readonly BoardSpec Board = new("cpm", "CP/M", [], [64], 64, [2_000_000, 3_000_000, 4_000_000], 4_000_000,
        [new("cpu", "CPU", ParameterKind.Model,
            [new("z80", "Z80"), new("8080", "8080"), new("8085", "8085")], "z80")]);

    public static ConfigurationCatalog Catalog { get; } = new("cpm", [Board], [], [],
        [.. CpmProfile.All.Select(profile => new MachineConfiguration(profile.Id, profile.DisplayName, Board.Key, [],
            BuiltIn: true,
            Parameters: new Dictionary<string, string> { ["cpu"] = CpuKey(profile.Cpu) })
            .WithNumberParameter(MachineConfiguration.RamParameter, 64).WithNumberParameter(MachineConfiguration.ClockParameter, profile.ClockHz))]);

    public static MachineConfiguration For(CpmProfile profile) => Catalog.Presets.Single(item => item.Id == profile.Id);

    public static CpmProfile? Resolve(MachineConfiguration configuration)
    {
        if (configuration.BoardKey != Board.Key || !new ConfigurationValidator(Catalog).Validate(configuration).IsValid
            || configuration.NumberParameter(MachineConfiguration.ClockParameter) is { } clock && !Board.ClocksHz.Contains(clock))
            return null;
        string cpu = configuration.Parameter("cpu", "z80")!;
        CpmProfile? profile = CpmProfile.All.FirstOrDefault(item => CpuKey(item.Cpu) == cpu);
        return profile is null ? null : profile with { ClockHz = (int)(configuration.NumberParameter(MachineConfiguration.ClockParameter) ?? profile.ClockHz) };
    }

    private static string CpuKey(CpmCpu cpu) => cpu switch
    {
        CpmCpu.Z80 => "z80",
        CpmCpu.I8080 => "8080",
        CpmCpu.I8085 => "8085",
        _ => throw new ArgumentOutOfRangeException(nameof(cpu))
    };
}
