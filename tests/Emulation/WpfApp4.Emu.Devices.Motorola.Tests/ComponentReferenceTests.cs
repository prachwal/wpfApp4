using WpfApp4.Emu.Devices.Pia;

namespace WpfApp4.Emu.Devices.Motorola.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.Motorola", typeof(Pia6820).Assembly.GetName().Name);
    }
}
