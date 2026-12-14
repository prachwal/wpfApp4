using WpfApp4.Emu.Music.Sid;

namespace WpfApp4.Emu.Music.Sid.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Music.Sid", typeof(SidPlayer).Assembly.GetName().Name);
    }
}
