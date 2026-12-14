using WpfApp4.Emu.Media.Amstrad;

namespace WpfApp4.Emu.Media.Amstrad.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Media.Amstrad", typeof(CpcDskMedia).Assembly.GetName().Name);
    }
}
