using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga;

public sealed class AmigaModule : MachineModuleBase
{
    public const string ModuleId = "amiga";

    public AmigaModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Amiga",
                Order: 69,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "A",
                BadgeBackground: "#C9C4B4",
                BadgeForeground: "#26303A",
                BadgeCaptionSize: 17,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Amiga;component/Resources/AmigaBadge.xaml"),
            typeof(AmigaEmulatorSession), typeof(AmigaViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorJoystickController), typeof(IEmulatorPrinterController))
    {
    }

    public override string Name => "Commodore Amiga 500";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        base.RegisterServices(services, configuration);
        services.AddSingleton(AmigaConfigurationCatalog.Catalog);
    }
}
