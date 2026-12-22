using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

public sealed class Vic20ConfigurationTests
{
    [Theory]
    [InlineData("pal", 0, Vic20RamBlocks.None, Vic20Machine.PalClockHz)]
    [InlineData("ntsc", 5, Vic20RamBlocks.At0400 | Vic20RamBlocks.At4000, Vic20Machine.NtscClockHz)]
    [InlineData("pal", 15, (Vic20RamBlocks)15, Vic20Machine.PalClockHz)]
    public void RegionAndRamBlocksArePreserved(string region, int blocks, Vic20RamBlocks expected, int clock)
    {
        var config = Vic20Configurations.For(region, blocks);
        Assert.True(new ConfigurationValidator(Vic20Configurations.Catalog).Validate(config).IsValid);
        Assert.Equal(region, Vic20Configurations.RomSetFor(config).Id);
        Assert.Equal(expected, Vic20Configurations.RamBlocksFor(config));
        Assert.Equal(clock, config.NumberParameter(MachineConfiguration.ClockParameter));
    }

    [Fact]
    public void RejectsUnknownRamBlocks() =>
        Assert.False(new ConfigurationValidator(Vic20Configurations.Catalog).Validate(Vic20Configurations.For("pal", 16)).IsValid);
}
