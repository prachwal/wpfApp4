using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Kaypro.Tests;

public sealed class KayproConfigurationTests
{
    [Theory]
    [InlineData(0, "kaypro-ii", "builtin")]
    [InlineData(1, "kaypro-ii", "149c")]
    [InlineData(2, "kaypro-4", "146")]
    public void BoardAndRomReachFactory(int index, string board, string rom)
    {
        var config = KayproConfigurations.For(KayproProfile.All[index]);
        Assert.True(new ConfigurationValidator(KayproConfigurations.Catalog).Validate(config).IsValid);
        Assert.Equal(board, config.BoardKey);
        Assert.Equal(rom, KayproConfigurations.RomSetFor(config).Id);
        var machine = KayproMachine.Create(config);
        Assert.Equal(KayproProfile.DefaultClockHz, machine.Machine.Timing.CpuClockHz);
    }

    [Fact]
    public void RejectsRomForOtherBoard()
    {
        var config = KayproConfigurations.For(KayproProfile.Kaypro2Rom) with
        {
            Parameters = new Dictionary<string, string> { ["romSet"] = "146" }
        };
        Assert.False(new ConfigurationValidator(KayproConfigurations.Catalog).Validate(config).IsValid);
    }
}
