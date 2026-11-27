using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Emu.Music.Sid;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Music;

public sealed class MusicModule : IAppModule
{
    public const string ModuleId = "music";

    public string Id => ModuleId;

    public string Name => "Music Player";

    public int Order => 75;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Register IMusicFormat plugins — adding AY, AdLib, Pokey, Trackers later is just one line here
        services.AddSingleton<IMusicFormat, SidFormat>();

        services.AddSingleton<MusicFormatRegistry>(sp => new MusicFormatRegistry(sp.GetServices<IMusicFormat>()));
        services.AddSingleton<MusicViewModel>();
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Music", "\uE8D6", typeof(MusicViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Music;component/Views/MusicTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.music",
            localizationService.GetString("Cmd_GoMusic"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+7",
            () => navigationService.NavigateTo<MusicViewModel>()));
    }
}
