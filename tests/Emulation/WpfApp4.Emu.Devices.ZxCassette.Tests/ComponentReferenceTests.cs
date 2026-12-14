using WpfApp4.Emu.Devices.ZxCassette;

namespace WpfApp4.Emu.Devices.ZxCassette.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.ZxCassette", typeof(ZxCassetteTape).Assembly.GetName().Name);
    }
}
