using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.ChipDemos.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.ChipDemos;

/// <summary>
/// Chip demos page: the demos of the chip engine (PIT, PPI, PC speaker, VIA, PIA and the register testers).
/// The page and MCP drive the same view model; MCP reaches it only through <see cref="IChipDemosController"/>.
/// </summary>
public sealed class ChipDemosModule : IAppModule
{
    public const string ModuleId = "chipdemos";

    public string Id => ModuleId;

    public string Name => "Chip demos";

    public int Order => 72;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<ChipDemosViewModel>();
        services.AddSingleton<IChipDemosController>(provider => provider.GetRequiredService<ChipDemosViewModel>());
        services.AddSingleton(new HomeTabDescriptor(ModuleId, "Nav_ChipDemos", typeof(ChipDemosViewModel), Order));
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.ChipDemos;component/Views/ChipDemosTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();
        IModuleCatalog? moduleCatalog = services.GetService<IModuleCatalog>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.chipdemos",
            localizationService.GetString("Cmd_GoChipDemos"),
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
