using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

        // One per machine on the start page; see MachineInstances.
        services.TryAddScoped<MachineCopy>();
        services.AddScoped<CpmEmulatorSession>(sp => new CpmEmulatorSession(
            CpmEmulatorSession.DriveDirectoryFor(sp.GetRequiredService<MachineCopy>().Number)));
        services.AddScoped<CpmViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<CpmViewModel>());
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
            async () => await navigationService.NavigateToAsync<CpmViewModel>()));
    }
}
