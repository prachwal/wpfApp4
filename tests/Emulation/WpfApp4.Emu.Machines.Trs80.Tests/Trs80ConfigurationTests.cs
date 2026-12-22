using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Trs80.Tests;

public sealed class Trs80ConfigurationTests
{
    [Theory]
    [InlineData(0, 16, false, "level2")]
    [InlineData(1, 48, true, "demo")]
    public void ParametersReachMachine(int profile, int ram, bool expansion, string romSet)
    {
        var config = Trs80Configurations.For(Trs80Profile.All[profile], ram, expansion);
        Assert.True(new ConfigurationValidator(Trs80Configurations.Catalog).Validate(config).IsValid);
        Assert.Equal(romSet, Trs80Configurations.RomSetFor(config).Id);
        var machine = Trs80Machine.Create(config, new byte[Trs80Machine.RomLength]);
        Assert.Equal(ram, machine.RamKb);
        Assert.Equal(expansion, machine.HasExpansionInterface);
    }

    [Fact]
    public void RejectsRamBeyondKeyboardUnitWithoutExpansion()
    {
        var config = Trs80Configurations.For(Trs80Profile.All[1], 48, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => Trs80Machine.Create(config, new byte[Trs80Machine.RomLength]));
    }
}
