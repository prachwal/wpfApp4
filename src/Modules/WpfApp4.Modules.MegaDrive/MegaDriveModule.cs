using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.MegaDrive.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.MegaDrive;

public sealed class MegaDriveModule : IAppModule
{
    public const string ModuleId = "megadrive";
    public string Id => ModuleId;
    public string Name => "Sega Mega Drive";
    public int Order => 67;
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<MegaDriveEmulatorSession>();
        services.AddScoped<MegaDriveViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<MegaDriveViewModel>());
        services.AddScoped<IEmulatorCartridgeController>(provider => provider.GetRequiredService<MegaDriveViewModel>());
    }
    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new(ModuleId, "Nav_MegaDrive", "", typeof(MegaDriveViewModel), Order)];
    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.MegaDrive;component/Resources/MegaDriveTemplates.xaml", UriKind.Absolute)];
    }
    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry); ArgumentNullException.ThrowIfNull(services);
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        INavigationService navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.megadrive", localization.GetString("Nav_MegaDrive"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<MegaDriveViewModel>()));
    }
}
