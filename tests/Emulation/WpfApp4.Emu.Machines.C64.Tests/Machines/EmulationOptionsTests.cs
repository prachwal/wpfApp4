using WpfApp4.Emu.Machines.Options;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Machines;

public sealed class EmulationOptionsTests
{
    [Fact]
    public void ConfigurationsDirectory_IsThisAppsLibrary_NotTheSourceApps()
    {
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "configurations");

        Assert.Equal(expected, new EmulationOptions().ConfigurationsDirectory);
    }
}
