using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.AtariSt.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.AtariSt;

public sealed class AtariStModule : MachineModuleBase
{
    public const string ModuleId = "atarist";

    public AtariStModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_AtariSt",
                Order: 64,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "ST",
                BadgeBackground: "#3B4046",
                BadgeCaptionSize: 14,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.AtariSt;component/Resources/AtariStBadge.xaml"),
            typeof(AtariStEmulatorSession), typeof(AtariStViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "Atari ST";


    public override void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        var localization = services.GetRequiredService<ILocalizationService>();
        var navigation = services.GetRequiredService<INavigationService>();
        var title = localization.GetString("Nav_AtariSt");
        commandRegistry.Register(new CommandPaletteItem("nav.atarist", title == "Nav_AtariSt" ? "Atari ST" : title,
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<AtariStViewModel>()));
    }
}
