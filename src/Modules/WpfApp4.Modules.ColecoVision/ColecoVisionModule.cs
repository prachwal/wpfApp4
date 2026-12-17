using WpfApp4.Modules.ColecoVision.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.ColecoVision;

public sealed class ColecoVisionModule : MachineModuleBase
{
    public const string ModuleId = "colecovision";

    public ColecoVisionModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_ColecoVision",
                Order: 71,
                Glyph: "\uE7FC",
                BadgeCaption: "CV",
                BadgeBackground: "#212529",
                BadgeForeground: "#F8F9FA",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.ColecoVision;component/Resources/ColecoVisionBadge.xaml"),
            typeof(ColecoVisionEmulatorSession), typeof(ColecoVisionViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController))
    {
    }

    public override string Name => "ColecoVision";
}
