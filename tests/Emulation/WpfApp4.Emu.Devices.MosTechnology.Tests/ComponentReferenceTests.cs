using WpfApp4.Emu.Devices.Cia;

namespace WpfApp4.Emu.Devices.MosTechnology.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.MosTechnology", typeof(Cia6526).Assembly.GetName().Name);
    }
}
