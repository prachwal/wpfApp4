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
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_RasterDisplay", "\uE7F4", typeof(RasterDisplayViewModel), Order)
    ];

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

        commandRegistry.Register(new CommandPaletteItem(
            "nav.raster-display",
            localizationService.GetString("Cmd_GoRasterDisplay"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+4",
            () => navigationService.NavigateTo<RasterDisplayViewModel>()));
    }
}
