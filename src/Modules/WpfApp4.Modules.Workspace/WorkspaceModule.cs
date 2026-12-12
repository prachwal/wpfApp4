using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Workspace;

public sealed class WorkspaceModule : IAppModule
{
    public const string ModuleId = "workspace";

    public string Id => ModuleId;

    public string Name => "Workspace";

    public int Order => 10;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<IAutoSaveParticipant>(sp => sp.GetRequiredService<WorkspaceViewModel>());
        services.AddSingleton(new HomeTabDescriptor(ModuleId, "Nav_Workspace", typeof(WorkspaceViewModel), Order));
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Workspace;component/Views/WorkspaceTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();
        IModuleCatalog? moduleCatalog = services.GetService<IModuleCatalog>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.workspace",
            localizationService.GetString("Cmd_GoWorkspace"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+2",
            async () =>
            {
                IReadOnlyList<ModuleNavigationDescriptor>? homeNav = moduleCatalog?.GetModule("home")?.GetNavigationItems();
                Type? homeType = homeNav is { Count: > 0 } ? homeNav[0].ViewModelType : null;
                if (homeType is not null)
                {
                    await navigationService.NavigateToAsync(homeType, ModuleId).ConfigureAwait(true);
                }
                else
                {
                    await navigationService.NavigateToAsync<WorkspaceViewModel>().ConfigureAwait(true);
                }
            }));
    }
}
