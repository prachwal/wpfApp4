using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Cpm.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Cpm;

public sealed class CpmModule : IAppModule
{
    public const string ModuleId = "cpm";

    public string Id => ModuleId;

    public string Name => "CP/M";

    public int Order => 65;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<CpmEmulatorSession>(_ => new CpmEmulatorSession());
        services.AddSingleton<CpmViewModel>();
        services.AddSingleton<IEmulatorRuntimeController>(sp => sp.GetRequiredService<CpmViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Cpm", "", typeof(CpmViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Cpm;component/Resources/CpmTemplates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.cpm",
            localizationService.GetString("Nav_Cpm"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            () => navigationService.NavigateTo<CpmViewModel>()));
    }
}
