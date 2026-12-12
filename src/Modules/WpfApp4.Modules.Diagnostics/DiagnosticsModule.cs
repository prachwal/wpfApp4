using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Diagnostics;

public sealed class DiagnosticsModule : IAppModule
{
    public const string ModuleId = "diagnostics";

    public string Id => ModuleId;

    public string Name => "Diagnostics";

    public int Order => 50;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<DiagnosticsViewModel>();
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Diagnostics", "\uE9D9", typeof(DiagnosticsViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Diagnostics;component/Views/DiagnosticsTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.diagnostics",
            localizationService.GetString("Cmd_GoDiagnostics"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+3",
            async () => await navigationService.NavigateToAsync<DiagnosticsViewModel>()));
    }
}
