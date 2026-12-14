using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.Machines.ZxSpectrum.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Machines.ZxSpectrum", typeof(ZxBus).Assembly.GetName().Name);
    }
}
