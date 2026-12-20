using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Einstein.Services;
using WpfApp4.Modules.Einstein.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Einstein;

public sealed class EinsteinModule : MachineModuleBase
{
    public const string ModuleId = "einstein";

    public EinsteinModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Einstein",
                Order: 80,
                Glyph: "\uE7FC",
                BadgeCaption: "TE",
                BadgeBackground: "#1A1A1A",
                BadgeForeground: "#00FF66",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Einstein;component/Resources/EinsteinBadge.xaml"),
            typeof(EinsteinEmulatorSession), typeof(EinsteinViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorPrinterController), typeof(IEmulatorSerialHost))
    {
    }

    public override string Name => "Tatung Einstein";
}
