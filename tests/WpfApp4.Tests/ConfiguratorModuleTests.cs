using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Modules;
using Xunit;

namespace WpfApp4.Tests;

/// <summary>The designer module gets its catalog and library from the shared services, not from PC types (ModuleAssemblyLoadContext shares only the two Abstractions assemblies).</summary>
public sealed class ConfiguratorModuleTests
{
    [Fact]
    public void EveryMachineModule_RegistersAConfigurationController()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "true",
            }).Build();
        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);
        var machines = catalog.LoadedModules.OfType<MachineModuleBase>().ToArray();
        Assert.NotEmpty(machines);
        foreach (var machine in machines)
        {
            ServiceCollection services = new();
            machine.RegisterServices(services, configuration);
            Assert.True(services.Any(service => service.ServiceType == typeof(IEmulatorConfigurationController)), machine.Id);
        }
    }

    [Fact]
    public void Configurator_UsesTheCatalogAndLibraryRegisteredByTheMachineModule()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "true",
            })
            .Build();
        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);
        Assert.True(catalog.Entries.All(entry => entry.IsLoaded), string.Join("; ", catalog.Entries.Where(entry => !entry.IsLoaded).Select(entry => entry.Id + ": " + entry.ErrorMessage)));
        ServiceCollection services = new();
        foreach (IAppModule module in catalog.LoadedModules)
        {
            module.RegisterServices(services, configuration);
        }

        IAppModule designer = Assert.Single(catalog.LoadedModules, module => module.Id == "configurator");
        Assert.Contains(services, item => item.ServiceType.FullName == "WpfApp4.Modules.Configurator.ViewModels.ConfiguratorViewModel");
        Assert.Contains(services, item => item.ServiceType == typeof(ConfigurationCatalog));
        Assert.Contains(services, item => item.ServiceType == typeof(ConfigurationStore));
        Assert.Contains(services, item => item.ServiceType == typeof(HomeTabDescriptor) && ((HomeTabDescriptor?)item.ImplementationInstance)?.Id == "configurator");

        // The designer's own assembly names no PC type: what it knows of a machine is IEmulatorConfigurationController.Catalog.
        string[] references = [.. designer.GetType().Assembly.GetReferencedAssemblies().Select(name => name.Name!)];
        Assert.DoesNotContain(references, name => name.StartsWith("WpfApp4.Emu.Machines", StringComparison.Ordinal));
    }
}
