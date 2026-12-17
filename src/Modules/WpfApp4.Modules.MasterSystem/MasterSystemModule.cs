using WpfApp4.Modules.MasterSystem.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.MasterSystem;

public sealed class MasterSystemModule : MachineModuleBase
{
    public const string ModuleId = "mastersystem";

    public MasterSystemModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_MasterSystem",
                Order: 75,
                Glyph: "\uE7FC",
                BadgeCaption: "SMS",
                BadgeBackground: "#1C2833",
                BadgeForeground: "#F8F9FA",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.MasterSystem;component/Resources/MasterSystemBadge.xaml"),
            typeof(SmsEmulatorSession), typeof(MasterSystemViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector))
    {
    }

    public override string Name => "Sega Master System / Game Gear";
}
