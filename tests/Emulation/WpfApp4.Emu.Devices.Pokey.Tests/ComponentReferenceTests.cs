using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.Devices.Pokey.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.Pokey", typeof(AtariPokey).Assembly.GetName().Name);
    }
}
