using WpfApp4.Modules.Zx80;

namespace WpfApp4.Modules.Zx80.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Modules.Zx80", typeof(Zx80Module).Assembly.GetName().Name);
    }
}
