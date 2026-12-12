using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh;

public sealed class MacintoshModule : MachineModuleBase
{
    public const string ModuleId = "macintosh";

    public MacintoshModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Macintosh",
                Order: 65,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "MAC",
                BadgeBackground: "#D5CFC3",
                BadgeForeground: "#E8E4DA",
                BadgeCaptionSize: 8,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Macintosh;component/Resources/MacintoshBadge.xaml"),
            typeof(MacintoshEmulatorSession), typeof(MacintoshViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "Macintosh Classic";
}
