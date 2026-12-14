using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Floppy.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.Floppy", typeof(FloppyFormats).Assembly.GetName().Name);
    }
}
