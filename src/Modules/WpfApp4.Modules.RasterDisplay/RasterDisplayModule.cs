using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Modules.RasterDisplay.Glyphs;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.Modules.RasterDisplay.Services;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.RasterDisplay;

public sealed class RasterDisplayModule : IAppModule
{
    public const string ModuleId = "raster-display";

    public string Id => ModuleId;

    public string Name => "Raster Display";

    public int Order => 60;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IRasterDisplaySurface, TripleBufferedRasterSurface>();
        services.AddSingleton<IRasterPopOutWindowService, RasterPopOutWindowService>();

        // One dedicated loader class per binary glyph font file
        services.AddSingleton<IGlyphFontSource, IbmVga16FontSource>();
        services.AddSingleton<IGlyphFontSource, IbmBios8FontSource>();
        services.AddSingleton<IGlyphFontSource, LinuxPsfFontSource>();
        services.AddSingleton<IGlyphFontSource, Commodore64LowerFontSource>();
        services.AddSingleton<IGlyphFontSource, ZxSpectrumCh8FontSource>();
        services.AddSingleton<IGlyphFontSource, DecVt100RomFontSource>();
        services.AddSingleton<IGlyphFontSource, Apple1RomFontSource>();
        services.AddSingleton<IGlyphFontSource, IbmCga8RomFontSource>();
        services.AddSingleton<IGlyphFontSource, IbmMda14RomFontSource>();
        services.AddSingleton<IGlyphFontSource, Kaypro10RomFontSource>();
        services.AddSingleton<IGlyphFontSource, AmstradCpcRomFontSource>();

        services.AddSingleton<RasterDisplayViewModel>();
        services.AddSingleton<IRasterDisplayController>(provider => provider.GetRequiredService<RasterDisplayViewModel>());
        services.AddSingleton(new HomeTabDescriptor(ModuleId, "Nav_RasterDisplay", typeof(RasterDisplayViewModel), 20));
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.RasterDisplay;component/Views/RasterDisplayTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();
        IModuleCatalog? moduleCatalog = services.GetService<IModuleCatalog>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.raster-display",
            localizationService.GetString("Cmd_GoRasterDisplay"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+4",
            async () =>
            {
                IReadOnlyList<ModuleNavigationDescriptor>? homeNav = moduleCatalog?.GetModule("home")?.GetNavigationItems();
                Type? homeType = homeNav is { Count: > 0 } ? homeNav[0].ViewModelType : null;
                if (homeType is not null)
                {
                    await navigationService.NavigateToAsync(homeType, ModuleId).ConfigureAwait(true);
                }
                else
                {
                    await navigationService.NavigateToAsync<RasterDisplayViewModel>().ConfigureAwait(true);
                }
            }));
    }
}
