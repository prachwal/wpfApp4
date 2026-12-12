using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Macintosh;

public sealed class MacintoshModule : IAppModule
{
    public const string ModuleId = "macintosh";
    public string Id => ModuleId;
    public string Name => "Macintosh Classic";
    public int Order => 65;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<MacintoshEmulatorSession>();
        services.AddScoped<MacintoshViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<MacintoshViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [new(ModuleId, "Nav_Macintosh", "", typeof(MacintoshViewModel), Order)];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Macintosh;component/Resources/MacintoshTemplates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        INavigationService navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.macintosh", localization.GetString("Nav_Macintosh"), localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<MacintoshViewModel>()));
    }
}
