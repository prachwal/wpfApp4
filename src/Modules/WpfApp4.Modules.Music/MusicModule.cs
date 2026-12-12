using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Music.AdLib;
using WpfApp4.Emu.Music.Ay;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Emu.Music.Paula;
using WpfApp4.Emu.Music.Sap;
using WpfApp4.Emu.Music.Sid;
using WpfApp4.Emu.Music.Trackers;
using WpfApp4.Modules;
using WpfApp4.Modules.Music.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Music;

public sealed class MusicModule : IAppModule
{
    public const string ModuleId = "music";
    public const string AdLibTesterNavId = "music-adlib";

    public string Id => ModuleId;

    public string Name => "Music Player";

    public int Order => 75;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Register IMusicFormat plugins — SID, AY (ZXAY/PSG/YM/VTX), SAP (POKEY), Trackers (PT2/PT3/STC), AdLib OPL2 (IMF), and Amiga Paula (MOD/8SVX)
        services.AddSingleton<IMusicFormat, SidFormat>();
        services.AddSingleton<IMusicFormat, AyFormat>();
        services.AddSingleton<IMusicFormat, YmFormat>();
        services.AddSingleton<IMusicFormat, PsgFormat>();
        services.AddSingleton<IMusicFormat, VtxFormat>();
        services.AddSingleton<IMusicFormat, SapFormat>();
        services.AddSingleton<IMusicFormat, Pt3Format>();
        services.AddSingleton<IMusicFormat, Pt2Format>();
        services.AddSingleton<IMusicFormat, StcFormat>();
        services.AddSingleton<IMusicFormat, ImfFormat>();
        services.AddSingleton<IMusicFormat, ModFormat>();
        services.AddSingleton<IMusicFormat, SvxFormat>();

        services.AddSingleton<MusicFormatRegistry>(sp => new MusicFormatRegistry(sp.GetServices<IMusicFormat>()));
        services.AddSingleton<MusicViewModel>();
        services.AddSingleton<IMusicPlaybackController>(sp => sp.GetRequiredService<MusicViewModel>());

        services.AddSingleton<IAdLibAudioOutput, WinMmAdLibAudioOutput>();
        services.AddSingleton<AdLibTesterViewModel>();
        services.AddSingleton<IAdLibTesterController>(sp => sp.GetRequiredService<AdLibTesterViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Music", "\uE8D6", typeof(MusicViewModel), Order),
        new ModuleNavigationDescriptor(AdLibTesterNavId, "Nav_AdLibTester", "\uE8D6", typeof(AdLibTesterViewModel), Order + 1)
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
            async () => await navigationService.NavigateToAsync<MusicViewModel>()));
    }
}
