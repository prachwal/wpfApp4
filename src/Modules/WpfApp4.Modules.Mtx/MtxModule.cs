using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Mtx.Services;
using WpfApp4.Modules.Mtx.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx;

public sealed class MtxModule : MachineModuleBase
{
    public const string ModuleId = "mtx";

    public MtxModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Mtx",
                Order: 81,
                Glyph: "\uE7FC",
                BadgeCaption: "MTX",
                BadgeBackground: "#1A1A1A",
                BadgeForeground: "#FF6600",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Mtx;component/Resources/MtxBadge.xaml"),
            typeof(MtxEmulatorSession), typeof(MtxViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorDiskDrives), typeof(IEmulatorPrinterController), typeof(IEmulatorSerialHost), typeof(IEmulatorCopyExpansions),
            typeof(IEmulatorHardDiskController))
    {
    }

    public override string Name => "Memotech MTX 500 / 512";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddExpansions(MtxExpansions.All);
    }
}
