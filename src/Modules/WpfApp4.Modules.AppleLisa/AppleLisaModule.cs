using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.AppleLisa;

public sealed class AppleLisaModule : MachineModuleBase
{
    public const string ModuleId = "applelisa";

    public AppleLisaModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_AppleLisa",
                Order: 68,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "LISA",
                BadgeBackground: "#D9D3C5",
                BadgeForeground: "#8FD0E8",
                BadgeCaptionSize: 9.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.AppleLisa;component/Resources/AppleLisaBadge.xaml"),
            typeof(AppleLisaEmulatorSession), typeof(AppleLisaViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorPointerInput), typeof(IEmulatorPointerPosition),
            typeof(IEmulatorDiskDrives), typeof(IEmulatorHardDiskController))
    {
    }

    public override string Name => "Apple Lisa";
}
