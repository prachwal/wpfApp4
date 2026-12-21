using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Svi.Services;
using WpfApp4.Modules.Svi.ViewModels;
using WpfApp4.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WpfApp4.Modules.Svi;

public sealed class SviModule : MachineModuleBase
{
    public const string ModuleId = "svi";

    public SviModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Svi",
                Order: 76,
                Glyph: "\uE7FC",
                BadgeCaption: "SVI",
                BadgeBackground: "#212529",
                BadgeForeground: "#F8F9FA",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Svi;component/Resources/SviBadge.xaml"),
            typeof(SviEmulatorSession), typeof(SviViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector), typeof(IEmulatorCopyExpansions), typeof(IEmulatorPrinterController), typeof(IEmulatorVideoConnection), typeof(IEmulatorSerialHost))
    {
    }

    public override string Name => "Spectravideo SVI";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddExpansions(SviExpansions.All);
    }
}
