using Microsoft.Extensions.Configuration;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Pc;

public sealed class PcModule : IAppModule
{
    public const string ModuleId = PcExpansions.MachineId;

    public string Id => ModuleId;

    public string Name => "IBM PC";

    public int Order => 71;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<PcEmulatorSession>();
        services.AddScoped<PcViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<PcViewModel>());
        services.AddExpansions(PcExpansions.All);
        // The host (MCP machine_configure) describes the catalog from here; the type is shared, the data is the module's.
        services.TryAddSingleton(PcModuleConfigurations.Catalog);

        // The user's configuration profiles (one file each) next to the built-in presets of the PC boards. Nothing is read until it is asked for.
        string directory = configuration["Emulation:ConfigurationsDirectory"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "configurations");
        services.TryAddSingleton(sp => new ConfigurationStore(PcModuleConfigurations.Catalog.Presets, directory, sp.GetService<ILogger<ConfigurationStore>>()));
        services.TryAddSingleton<IConfigurationStore>(sp => sp.GetRequiredService<ConfigurationStore>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Pc", "", typeof(PcViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Pc;component/Resources/PcTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.pc",
            localizationService.GetString("Cmd_GoPc"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<PcViewModel>()));
    }
}
