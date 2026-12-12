using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Home;

public sealed class HomeModule : IAppModule
{
    public const string ModuleId = "home";

    public string Id => ModuleId;

    public string Name => "Home";

    public int Order => 0;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<HomeViewModel>();
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Home", "\uE80F", typeof(HomeViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Home;component/Views/HomeTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.home",
            localizationService.GetString("Cmd_GoHome"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+1",
            async () => await navigationService.NavigateToAsync<HomeViewModel>()));
    }
}
