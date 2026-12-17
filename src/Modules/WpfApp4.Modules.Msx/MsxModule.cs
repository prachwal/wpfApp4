using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Msx;

public sealed class MsxModule : MachineModuleBase
{
#if MSX2
    public const string ModuleId = "msx2";
#else
    public const string ModuleId = "msx";
#endif

    public MsxModule()
        : base(new MachinePresentation(
                ModuleId,
#if MSX2
                "Nav_Msx2",
#else
                "Nav_Msx",
#endif
                Order: 59,
                Glyph: "\uE7F4", // TVMonitor
                BadgeCaption: "MSX",
                BadgeBackground: "#14479E",
                BadgeCaptionSize: 12.5,
#if MSX2
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Msx2;component/Resources/Msx2Badge.xaml"),
#else
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Msx;component/Resources/MsxBadge.xaml"),
#endif
            typeof(MsxEmulatorSession), typeof(MsxViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => ModuleId == "msx2" ? "MSX2" : "MSX";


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
            $"nav.{ModuleId}",
#if MSX2
            localizationService.GetString("Cmd_GoMsx2"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
#else
            localizationService.GetString("Cmd_GoMsx"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+9",
#endif
            async () => await navigationService.NavigateToAsync<MsxViewModel>()));
    }
}
