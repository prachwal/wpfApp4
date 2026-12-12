using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Msx;

public sealed class MsxModule : IAppModule
{
    public const string ModuleId = "msx";

    public string Id => ModuleId;

    public string Name => "MSX";

    public int Order => 59;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<MsxEmulatorSession>();
        services.AddScoped<MsxViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<MsxViewModel>());
        services.AddExpansions(MsxExpansions.All);
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Msx", "\uE7F8", typeof(MsxViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Msx;component/Views/MsxTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.msx",
            localizationService.GetString("Cmd_GoMsx"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+9",
            async () => await navigationService.NavigateToAsync<MsxViewModel>()));
    }
}
