using WpfApp4.Modules.Zx81;

namespace WpfApp4.Modules.Zx81.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Modules.Zx81", typeof(Zx81Module).Assembly.GetName().Name);
    }
}
