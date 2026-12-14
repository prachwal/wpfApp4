using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.WesternDigital.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.WesternDigital", typeof(Wd1793).Assembly.GetName().Name);
    }
}
