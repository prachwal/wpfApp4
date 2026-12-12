using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Amstrad.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Amstrad;

public sealed class AmstradModule : MachineModuleBase
{
    public const string ModuleId = "amstrad";

    public AmstradModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Amstrad",
                Order: 58,
                Glyph: "\uE7F4", // TVMonitor
                BadgeCaption: "CPC",
                BadgeBackground: "#232428",
                BadgeCaptionSize: 13,
                Accents:
                [
                    new BadgeAccent("#D7342C", X: 4, Width: 6.5, Top: 21, Height: 6, Radius: 1),
                    new BadgeAccent("#2FA84F", X: 11.75, Width: 6.5, Top: 21, Height: 6, Radius: 1),
                    new BadgeAccent("#2F6FD0", X: 19.5, Width: 6.5, Top: 21, Height: 6, Radius: 1),
                ]),
            typeof(CpcEmulatorSession), typeof(AmstradViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "Amstrad CPC";


    public override string TemplateFolder => "Views";

    public override void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.amstrad",
            localizationService.GetString("Cmd_GoAmstrad"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+8",
            async () => await navigationService.NavigateToAsync<AmstradViewModel>()));
    }
}
