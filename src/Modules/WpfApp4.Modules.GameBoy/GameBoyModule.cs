using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy;

public sealed class GameBoyModule : MachineModuleBase
{
    public const string ModuleId = "gameboy";

    public GameBoyModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_GameBoy",
                Order: 69,
                Glyph: "\uE7F7", // DeviceLaptopPic
                BadgeCaption: "GB",
                BadgeBackground: "#C7C2BA",
                BadgeForeground: "#2B2B2B",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.GameBoy;component/Resources/GameBoyBadge.xaml"),
            typeof(GameBoyEmulatorSession), typeof(GameBoyViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController))
    {
    }

    public override string Name => "Nintendo Game Boy";
}
