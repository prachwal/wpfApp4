using WpfApp4.Emu.Music.Trackers;

namespace WpfApp4.Emu.Music.Trackers.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Music.Trackers", typeof(Pt2Format).Assembly.GetName().Name);
    }
}
