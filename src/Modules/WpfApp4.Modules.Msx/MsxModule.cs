using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Msx;

public sealed class MsxModule : MachineModuleBase
{
    public const string ModuleId = "msx";

    public MsxModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Msx",
                Order: 59,
                Glyph: "\uE7F4", // TVMonitor
                BadgeCaption: "MSX",
                BadgeBackground: "#14479E",
                BadgeCaptionSize: 12.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Msx;component/Resources/MsxBadge.xaml"),
            typeof(MsxEmulatorSession), typeof(MsxViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "MSX";


    public override string TemplateFolder => "Views";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        base.RegisterServices(services, configuration);
        services.AddExpansions(MsxExpansions.All);
    }

    public override void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.msx",
            localizationService.GetString("Cmd_GoMsx"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+9",
            async () => await navigationService.NavigateToAsync<MsxViewModel>()));
    }
}
