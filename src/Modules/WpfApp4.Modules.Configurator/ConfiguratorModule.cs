using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Configurator.Services;
using WpfApp4.Modules.Configurator.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Configurator;

/// <summary>
/// Configuration designer page: board, cards in slots, jumpers, connectors and the profile library of a machine copy built from a configuration.
/// It edits through <see cref="ConfigurationWorkflow"/> and <c>ConfigurationEdits</c>, the code behind MCP <c>machine_configure</c>,
/// and reaches the machine only through <see cref="IEmulatorConfigurationController"/>; the module knows no PC types.
/// </summary>
public sealed class ConfiguratorModule : IAppModule
{
    public const string ModuleId = "configurator";

    public string Id => ModuleId;

    public string Name => "Configurator";

    public int Order => 73;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IConfigurableMachines, ConfigurableMachines>();
        services.AddSingleton<IConfigurationFileDialogs, ConfigurationFileDialogs>();
        services.AddSingleton<ConfiguratorViewModel>();
        services.AddSingleton(new HomeTabDescriptor(ModuleId, "Nav_Configurator", typeof(ConfiguratorViewModel), Order));
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Configurator;component/Views/ConfiguratorTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();
        IModuleCatalog? moduleCatalog = services.GetService<IModuleCatalog>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.configurator",
            localizationService.GetString("Cmd_GoConfigurator"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () =>
            {
                IReadOnlyList<ModuleNavigationDescriptor>? homeNav = moduleCatalog?.GetModule("home")?.GetNavigationItems();
                Type? homeType = homeNav is { Count: > 0 } ? homeNav[0].ViewModelType : null;
                if (homeType is not null)
                {
                    await navigationService.NavigateToAsync(homeType, ModuleId).ConfigureAwait(true);
                }
            }));
    }
}
