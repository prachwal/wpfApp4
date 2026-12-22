using WpfApp4.Emu.Abstractions.Configuration.Machines;
namespace WpfApp4.Emu.Machines.Cpm.Tests;

public sealed class CpmConfigurationTests
{
    [Theory]
    [InlineData("cpm-z80", CpmCpu.Z80, 4_000_000)]
    [InlineData("cpm-8080", CpmCpu.I8080, 2_000_000)]
    [InlineData("cpm-8085", CpmCpu.I8085, 3_000_000)]
    public void PresetsResolveToTheirProcessorAndClock(string id, CpmCpu cpu, int clock)
    {
        var config = CpmConfigurations.Catalog.Presets.Single(item => item.Id == id);
        var profile = CpmConfigurations.Resolve(config);
        Assert.NotNull(profile);
        Assert.Equal(cpu, profile.Cpu);
        Assert.Equal(clock, profile.ClockHz);
        Assert.Equal(64, config.NumberParameter(MachineConfiguration.RamParameter));
    }

    [Fact]
    public void InvalidSelectionsAreRejected()
    {
        var config = CpmConfigurations.For(CpmProfile.All[0]);
        Assert.Null(CpmConfigurations.Resolve(config with { BoardKey = "other" }));
        Assert.Null(CpmConfigurations.Resolve(config.WithNumberParameter(MachineConfiguration.RamParameter, 32)));
        Assert.Null(CpmConfigurations.Resolve(config.WithNumberParameter(MachineConfiguration.ClockParameter, 1)));
        Assert.Null(CpmConfigurations.Resolve(config with { Parameters = new Dictionary<string, string> { ["cpu"] = "6809" } }));
    }
}
