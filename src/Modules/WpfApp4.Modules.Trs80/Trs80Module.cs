using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Trs80.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Trs80;

public sealed class Trs80Module : IAppModule
{
    public const string ModuleId = "trs80";

    public string Id => ModuleId;

    public string Name => "TRS-80 Model I";

    public int Order => 66;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<Trs80EmulatorSession>(_ => new Trs80EmulatorSession());
        services.AddScoped<Trs80ViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<Trs80ViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Trs80", "", typeof(Trs80ViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Trs80;component/Resources/Trs80Templates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.trs80",
            localizationService.GetString("Nav_Trs80"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<Trs80ViewModel>()));
    }
}
