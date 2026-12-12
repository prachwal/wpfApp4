using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Amstrad.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Amstrad;

public sealed class AmstradModule : IAppModule
{
    public const string ModuleId = "amstrad";

    public string Id => ModuleId;

    public string Name => "Amstrad CPC";

    public int Order => 58;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<CpcEmulatorSession>();
        services.AddScoped<AmstradViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<AmstradViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Amstrad", "\uE7F8", typeof(AmstradViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Amstrad;component/Views/AmstradTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.amstrad",
            localizationService.GetString("Cmd_GoAmstrad"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+8",
            async () => await navigationService.NavigateToAsync<AmstradViewModel>()));
    }
}
