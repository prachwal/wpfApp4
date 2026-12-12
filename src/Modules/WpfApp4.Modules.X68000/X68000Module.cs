using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.X68000.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.X68000;

public sealed class X68000Module : MachineModuleBase
{
    public const string ModuleId = "x68000";

    public X68000Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_X68000",
                Order: 70,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "X68",
                BadgeBackground: "#E8E4DC",
                BadgeForeground: "#D8182A",
                BadgeCaptionSize: 12,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.X68000;component/Resources/X68000Badge.xaml"),
            typeof(X68000EmulatorSession), typeof(X68000ViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "Sharp X68000";


    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        base.RegisterServices(services, configuration);
        services.AddScoped<IEmulatorJoystickController>(sp => sp.GetRequiredService<X68000EmulatorSession>());
    }
}
