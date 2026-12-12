using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy;

public sealed class GameBoyModule : IAppModule
{
    public const string ModuleId = "gameboy";
    public string Id => ModuleId;
    public string Name => "Nintendo Game Boy";
    public int Order => 69;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<GameBoyEmulatorSession>();
        services.AddScoped<GameBoyViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<GameBoyViewModel>());
        services.AddScoped<IEmulatorCartridgeController>(provider => provider.GetRequiredService<GameBoyViewModel>());
        services.AddScoped<IEmulatorJoystickController>(provider => provider.GetRequiredService<GameBoyViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new(ModuleId, "Nav_GameBoy", "", typeof(GameBoyViewModel), Order)];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.GameBoy;component/Resources/GameBoyTemplates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);
        var localization = services.GetRequiredService<ILocalizationService>();
        var navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.gameboy", localization.GetString("Nav_GameBoy"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<GameBoyViewModel>()));
    }
}
