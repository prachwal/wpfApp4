using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

public sealed class Plus4ConfigurationTests
{
    [Theory]
    [InlineData("plus4-pal", "plus4", "pal", 64)]
    [InlineData("plus4-ntsc", "plus4", "ntsc", 64)]
    [InlineData("c16-pal", "c16", "pal", 16)]
    [InlineData("c16-ntsc", "c16", "ntsc", 16)]
    [InlineData("c116-pal", "c116", "pal", 16)]
    public void PresetSelectsBoardRamAndRom(string id, string board, string region, int ram)
    {
        var config = Plus4Configurations.For(id);
        Assert.True(new ConfigurationValidator(Plus4Configurations.Catalog).Validate(config).IsValid);
        Assert.Equal(board, config.BoardKey);
        Assert.Equal(ram, config.NumberParameter(MachineConfiguration.RamParameter));
        Assert.Equal(region, Plus4Configurations.RomSetFor(config).Id);
        Assert.Equal(region == "pal" ? Plus4Machine.PalClockHz : Plus4Machine.NtscClockHz, config.NumberParameter(MachineConfiguration.ClockParameter));
    }
}
