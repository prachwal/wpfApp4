using WpfApp4.Modules.CoCo.Services;
using WpfApp4.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WpfApp4.Modules.CoCo;

public sealed class CoCoModule : MachineModuleBase
{
    public const string ModuleId = "coco";

    public CoCoModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_CoCo",
                Order: 76,
                Glyph: "\uE765",
                BadgeCaption: "CoCo",
                BadgeBackground: "#1E3A2F",
                BadgeForeground: "#F8F9FA",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.CoCo;component/Resources/CoCoBadge.xaml"),
            typeof(CoCoEmulatorSession), typeof(CoCoViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector), typeof(IEmulatorCopyExpansions), typeof(IEmulatorPrinterController), typeof(IEmulatorSerialHost))
    {
    }

    public override string Name => "TRS-80 CoCo / Dragon 32";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddExpansions(CoCoExpansions.All);
    }
}
