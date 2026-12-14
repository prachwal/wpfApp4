using WpfApp4.Emu.Media.Pc;

namespace WpfApp4.Emu.Media.Pc.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Media.Pc", typeof(Fat12MediaFormat).Assembly.GetName().Name);
    }
}
