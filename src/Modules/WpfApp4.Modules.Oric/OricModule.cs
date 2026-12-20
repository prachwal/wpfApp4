using WpfApp4.Modules.Oric.Services;
using WpfApp4.Modules.Oric.ViewModels;
using WpfApp4.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WpfApp4.Modules.Oric;

public sealed class OricModule : MachineModuleBase
{
    public const string ModuleId = "oric";

    public OricModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Oric",
                Order: 83,
                Glyph: "\uE765",
                BadgeCaption: "ORIC",
                BadgeBackground: "#1C1C1C",
                BadgeForeground: "#E63329",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Oric;component/Resources/OricBadge.xaml"),
            typeof(OricEmulatorSession), typeof(OricViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector), typeof(IEmulatorPrinterController), typeof(IEmulatorSerialHost), typeof(IEmulatorCopyExpansions))
    {
    }

    public override string Name => "Tangerine Oric";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddExpansions(OricExpansions.All);
    }
}
