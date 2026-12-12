using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Console68000.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Console68000;

public sealed class Console68000Module : IAppModule
{
    public const string ModuleId = "console68000";

    public string Id => ModuleId;

    public string Name => "68000 Console";

    public int Order => 63;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<Console68000EmulatorSession>();
        services.AddScoped<Console68000ViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<Console68000ViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Console68000", "", typeof(Console68000ViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Console68000;component/Resources/Console68000Templates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.console68000",
            localizationService.GetString("Nav_Console68000"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<Console68000ViewModel>()));
    }
}
