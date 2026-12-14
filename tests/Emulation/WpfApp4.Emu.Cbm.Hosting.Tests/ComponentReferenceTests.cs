using WpfApp4.Emu.Cbm.Hosting;

namespace WpfApp4.Emu.Cbm.Hosting.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Cbm.Hosting", typeof(CbmEmulatorSession).Assembly.GetName().Name);
    }
}
