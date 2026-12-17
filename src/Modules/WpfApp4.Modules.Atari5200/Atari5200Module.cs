using WpfApp4.Modules.Atari5200.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atari5200;

public sealed class Atari5200Module : MachineModuleBase
{
    public const string ModuleId = "atari5200";

    public Atari5200Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Atari5200",
                Order: 73,
                Glyph: "\uE7FC",
                BadgeCaption: "5200",
                BadgeBackground: "#2C3E50",
                BadgeForeground: "#ECF0F1",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Atari5200;component/Resources/Atari5200Badge.xaml"),
            typeof(Atari5200EmulatorSession), typeof(Atari5200ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController))
    {
    }

    public override string Name => "Atari 5200";
}
