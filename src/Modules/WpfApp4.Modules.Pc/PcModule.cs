using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
            () => navigationService.NavigateTo<PcViewModel>()));
    }
}
