using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Modules.Settings.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Settings;

public sealed class SettingsModule : IAppModule
{
    public const string ModuleId = "settings";

    public string Id => ModuleId;

    public string Name => "Settings";

    public int Order => 100;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IAudioDeviceService, WinMmAudioDeviceService>();
        services.AddSingleton<IGamepadInputService, XInputGamepadService>();
        services.AddSingleton<SettingsViewModel>();
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Settings", "\uE713", typeof(SettingsViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Settings;component/Views/SettingsTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.settings",
            localizationService.GetString("Cmd_GoSettings"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+,",
            async () => await navigationService.NavigateToAsync<SettingsViewModel>()));
    }
}
