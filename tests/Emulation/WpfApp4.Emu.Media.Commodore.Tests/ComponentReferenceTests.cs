using WpfApp4.Emu.Media.Commodore;

namespace WpfApp4.Emu.Media.Commodore.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Media.Commodore", typeof(D64Media).Assembly.GetName().Name);
    }
}
