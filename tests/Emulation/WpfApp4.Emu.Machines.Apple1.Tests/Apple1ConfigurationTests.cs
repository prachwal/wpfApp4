using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Apple1.Tests;

public sealed class Apple1ConfigurationTests
{
    [Theory]
    [InlineData("apple1-woz", "woz", 1)]
    [InlineData("apple1-basic", "basic", 2)]
    [InlineData("apple1-minimonitor", "minimonitor", 0)]
    [InlineData("apple1-krusader", "krusader", 1)]
    public void FirmwareAndRamAreSelectable(string id, string romSet, int files)
    {
        var config = Apple1Configurations.For(Apple1Profile.FindById(id)!, 32);
        Assert.True(new ConfigurationValidator(Apple1Configurations.Catalog).Validate(config).IsValid);
        Assert.Equal(32, config.NumberParameter(MachineConfiguration.RamParameter));
        Assert.Equal(romSet, Apple1Configurations.RomSetFor(config).Id);
        Assert.Equal(files, Apple1Configurations.RomSetFor(config).Files.Count);
        var machine = Apple1Machine.Create(new Apple1Roms(new byte[Apple1Machine.MonitorLength]), ramKb: (int)config.NumberParameter(MachineConfiguration.RamParameter)!.Value);
        machine.Machine.Bus.Write(0x7000, 0x42);
        Assert.Equal(0x42, machine.Machine.Bus.Read(0x7000));
    }

    [Fact]
    public void RejectsUnsupportedRam() => Assert.False(new ConfigurationValidator(Apple1Configurations.Catalog)
        .Validate(Apple1Configurations.For(Apple1Profile.All[0], 24)).IsValid);
}
