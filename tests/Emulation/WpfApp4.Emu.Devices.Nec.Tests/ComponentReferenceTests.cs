using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Nec.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.Nec", typeof(DskImage).Assembly.GetName().Name);
    }
}
