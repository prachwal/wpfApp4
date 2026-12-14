using WpfApp4.Emu.Machines.Atari800;

namespace WpfApp4.Emu.Machines.Atari800.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Machines.Atari800", typeof(Atari800Machine).Assembly.GetName().Name);
    }
}
