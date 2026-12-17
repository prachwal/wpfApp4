using WpfApp4.Modules.Sg1000.Services;
using WpfApp4.Modules.Sg1000.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Sg1000;

public sealed class Sg1000Module : MachineModuleBase
{
    public const string ModuleId = "sg1000";

    public Sg1000Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Sg1000",
                Order: 72,
                Glyph: "\uE7FC",
                BadgeCaption: "SG",
                BadgeBackground: "#2C3E50",
                BadgeForeground: "#ECF0F1",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Sg1000;component/Resources/Sg1000Badge.xaml"),
            typeof(Sg1000EmulatorSession), typeof(Sg1000ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector))
    {
    }

    public override string Name => "Sega SG-1000 / SC-3000";
}
