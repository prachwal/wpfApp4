using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.SordM5.Services;
using WpfApp4.Modules.SordM5.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5;

public sealed class SordM5Module : MachineModuleBase
{
    public const string ModuleId = "sordm5";

    public SordM5Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_SordM5",
                Order: 79,
                Glyph: "\uE7FC",
                BadgeCaption: "M5",
                BadgeBackground: "#1A1A1A",
                BadgeForeground: "#00FF66",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.SordM5;component/Resources/SordM5Badge.xaml"),
            typeof(SordM5EmulatorSession), typeof(SordM5ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorCopyExpansions), typeof(IEmulatorSerialHost))
    {
    }

    public override string Name => "Sord M5";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddExpansions(SordM5Expansions.All);
    }
}
