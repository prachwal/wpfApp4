using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Cpm;
using Xunit;

namespace WpfApp4.Modules.Cpm.Tests;

public sealed class CpmModuleTests
{
    [Fact]
    public void RegistrationPreservesOtherCatalogsForMcp()
    {
        ServiceCollection services = new();
        services.AddSingleton(CpmConfigurations.Catalog with { MachineId = "other" });
        new CpmModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Equal(2, provider.GetServices<ConfigurationCatalog>().Count());
        Assert.Contains(provider.GetServices<ConfigurationCatalog>(), item => item.MachineId == "cpm");
    }
}
