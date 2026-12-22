using Microsoft.Extensions.Configuration;
using WpfApp4.Modules.Kaypro.Services;
using Xunit;

namespace WpfApp4.Modules.Kaypro.Tests;

public sealed class KayproConfiguredModelTests
{
    [Fact]
    public void ConfiguredModelSelectsKaypro4()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Emulation:Kaypro4Model"] = "true"
        }).Build();
        using var session = new KayproEmulatorSession(configuration);
        Assert.Equal("kaypro4-rom", session.SelectedProfile.Id);
    }
}
