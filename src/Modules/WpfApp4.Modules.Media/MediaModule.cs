using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Media.Amstrad;
using WpfApp4.Emu.Media.Apple2;
using WpfApp4.Emu.Media.Commodore;
using WpfApp4.Emu.Media.Pc;
using WpfApp4.Modules;
using WpfApp4.Modules.Media.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Media;

public sealed class MediaModule : IAppModule
{
    public const string ModuleId = "media";

    public string Id => ModuleId;

    public string Name => "Media Explorer";

    public int Order => 70;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Register IMediaFormat plugins — adding Amstrad/PC/Atari/Spectrum later is just adding one line here
        services.AddSingleton<IMediaFormat, D64MediaFormat>();
        services.AddSingleton<IMediaFormat, D71MediaFormat>();
        services.AddSingleton<IMediaFormat, D81MediaFormat>();
        services.AddSingleton<IMediaFormat, G64MediaFormat>();
        services.AddSingleton<IMediaFormat, T64MediaFormat>();
        services.AddSingleton<IMediaFormat, CbmTapMediaFormat>();
        services.AddSingleton<IMediaFormat, P00MediaFormat>();
        services.AddSingleton<IMediaFormat, Fat12MediaFormat>();
        services.AddSingleton<IMediaFormat, HddMediaFormat>();
        services.AddSingleton<IMediaFormat, CpcDskMediaFormat>();
        services.AddSingleton<IMediaFormat, CdtMediaFormat>();
        services.AddSingleton<IMediaFormat, ProDosMediaFormat>();
        services.AddSingleton<IMediaFormat, Dos33MediaFormat>();

        services.AddSingleton<MediaFormatRegistry>(sp => new MediaFormatRegistry(sp.GetServices<IMediaFormat>()));
        services.AddSingleton<IProgramMountLocator, ProgramMountLocator>();
        services.AddSingleton<MediaViewModel>();
        services.AddSingleton<IMediaBrowserController>(sp => sp.GetRequiredService<MediaViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Media", "\uEDA2", typeof(MediaViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Media;component/Views/MediaTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.media",
            localizationService.GetString("Cmd_GoMedia"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+6",
            async () => await navigationService.NavigateToAsync<MediaViewModel>()));
    }
}
