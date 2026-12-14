using WpfApp4.Emu.Machines.Msx;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Machines.Msx", typeof(MsxBus).Assembly.GetName().Name);
    }
}
