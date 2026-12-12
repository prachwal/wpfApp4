using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Atari800.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Atari800;

public sealed class Atari800Module : IAppModule
{
    public const string ModuleId = "atari800";

    public string Id => ModuleId;

    public string Name => "Atari 800 / 800XL";

    public int Order => 62;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<Atari800EmulatorSession>();
        services.AddScoped<Atari800ViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<Atari800ViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Atari800", "\uE7FC", typeof(Atari800ViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Atari800;component/Resources/Atari800Templates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        string navTitle = localizationService.GetString("Nav_Atari800");
        string label = string.Equals(navTitle, "Nav_Atari800", StringComparison.Ordinal)
            ? "Atari 800 / 800XL"
            : navTitle;

        commandRegistry.Register(new CommandPaletteItem(
            "nav.atari800",
            label,
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<Atari800ViewModel>()));
    }
}
