using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.ZxSpectrum;

public sealed class ZxSpectrumModule : MachineModuleBase
{
    public const string ModuleId = "zxspectrum";

    public ZxSpectrumModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_ZxSpectrum",
                Order: 60,
                Glyph: "\uE7F4", // TVMonitor
                BadgeCaption: "ZX",
                BadgeBackground: "#111111",
                BadgeCaptionSize: 14,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.ZxSpectrum;component/Resources/ZxSpectrumBadge.xaml"),
            typeof(ZxSpectrumEmulatorSession), typeof(ZxSpectrumViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "ZX Spectrum";


    public override void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.zxspectrum",
            localizationService.GetString("Cmd_GoZxSpectrum"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+0",
            async () => await navigationService.NavigateToAsync<ZxSpectrumViewModel>()));
    }
}
