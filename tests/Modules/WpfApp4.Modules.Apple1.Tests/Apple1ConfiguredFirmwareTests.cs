using Microsoft.Extensions.Configuration;
using WpfApp4.Modules.Apple1.Services;
using Xunit;

namespace WpfApp4.Modules.Apple1.Tests;

public sealed class Apple1ConfiguredFirmwareTests
{
    [Fact]
    public void ConfiguredFirmwareSelectsBuiltInMonitor()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Emulation:Apple1Firmware"] = "MiniMonitor"
        }).Build();
        using var session = new Apple1EmulatorSession(configuration);
        Assert.Equal("apple1-minimonitor", session.SelectedProfileId);
    }
}
