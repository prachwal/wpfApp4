using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Console6502.Tests;

public sealed class Console6502ConfigurationTests
{
    [Theory]
    [InlineData(0, 1_000_000)]
    [InlineData(1, 2_000_000)]
    [InlineData(2, 4_000_000)]
    public void PresetClockReachesMachine(int index, int clock)
    {
        var config = Console6502Configurations.For(Console6502Profile.All[index]);
        Assert.True(new ConfigurationValidator(Console6502Configurations.Catalog).Validate(config).IsValid);
        var machine = Console6502Machine.Create((int)config.NumberParameter(MachineConfiguration.ClockParameter)!.Value);
        Assert.Equal(clock, machine.Machine.Timing.CpuClockHz);
    }
}
