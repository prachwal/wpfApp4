using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Atari800.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Atari800;

public sealed class Atari800Module : MachineModuleBase
{
    public const string ModuleId = "atari800";

    public Atari800Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Atari800",
                Order: 62,
                Glyph: "\uE7F4", // TVMonitor
                BadgeCaption: "800",
                BadgeBackground: "#B7BABD",
                BadgeForeground: "#1C1C1C",
                BadgeCaptionSize: 13,
                Accents:
                [
                    new BadgeAccent("#C45A12", X: 4, Width: 5.5, Top: 21, Height: 6),
                    new BadgeAccent("#C45A12", X: 12.25, Width: 5.5, Top: 21, Height: 6),
                    new BadgeAccent("#C45A12", X: 20.5, Width: 5.5, Top: 21, Height: 6),
                ]),
            typeof(Atari800EmulatorSession), typeof(Atari800ViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "Atari 800 / 800XL";


    public override void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        string navTitle = localizationService.GetString("Nav_Atari800");
        string label = string.Equals(navTitle, "Nav_Atari800", StringComparison.Ordinal)
            ? "Atari 800 / 800XL"
            : navTitle;

        commandRegistry.Register(new CommandPaletteItem(
            "nav.atari800",
            label,
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<Atari800ViewModel>()));
    }
}
