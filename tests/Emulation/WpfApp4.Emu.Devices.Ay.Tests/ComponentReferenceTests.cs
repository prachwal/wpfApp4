using WpfApp4.Emu.Devices.Ay;

namespace WpfApp4.Emu.Devices.Ay.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.Ay", typeof(Ay38910).Assembly.GetName().Name);
    }
}
