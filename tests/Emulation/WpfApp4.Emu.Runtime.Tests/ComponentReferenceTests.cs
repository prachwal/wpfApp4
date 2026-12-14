using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Runtime.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Runtime", typeof(Machine).Assembly.GetName().Name);
    }
}
