using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.CreatiVision.Services;
using WpfApp4.Modules.CreatiVision.ViewModels;
using WpfApp4.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WpfApp4.Modules.CreatiVision;

public sealed class CreatiVisionModule : MachineModuleBase
{
    public const string ModuleId = "creativision";

    public CreatiVisionModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_CreatiVision",
                Order: 78,
                Glyph: "\uE7FC",
                BadgeCaption: "CRV",
                BadgeBackground: "#1A1A1A",
                BadgeForeground: "#00FF66",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.CreatiVision;component/Resources/CreatiVisionBadge.xaml"),
            typeof(CreatiVisionEmulatorSession), typeof(CreatiVisionViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController),
            typeof(IEmulatorCopyExpansions), typeof(IEmulatorUserPortController))
    {
    }

    public override string Name => "VTech CreatiVision";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddExpansions(CreatiVisionExpansions.All);
    }
}
