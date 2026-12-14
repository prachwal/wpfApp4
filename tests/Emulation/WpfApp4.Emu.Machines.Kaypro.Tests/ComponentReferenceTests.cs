using WpfApp4.Emu.Machines.Kaypro;

namespace WpfApp4.Emu.Machines.Kaypro.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Machines.Kaypro", typeof(KayproMachine).Assembly.GetName().Name);
    }
}
