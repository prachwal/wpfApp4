using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Devices.Commodore.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.Commodore", typeof(CassetteDeck).Assembly.GetName().Name);
    }
}
