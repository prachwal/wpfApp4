using WpfApp4.Modules.BbcMicro.Services;
using WpfApp4.Modules.BbcMicro.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.BbcMicro;

public sealed class BbcMicroModule : MachineModuleBase
{
    public const string ModuleId = "bbcmicro";

    public BbcMicroModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_BbcMicro",
                Order: 82,
                Glyph: "\uE765",
                BadgeCaption: "BBC",
                BadgeBackground: "#1C1C1C",
                BadgeForeground: "#FFD200",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.BbcMicro;component/Resources/BbcMicroBadge.xaml"),
            typeof(BbcMicroEmulatorSession), typeof(BbcMicroViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorDiskDrives), typeof(IEmulatorPrinterController), typeof(IEmulatorSerialHost))
    {
    }

    public override string Name => "Acorn BBC Micro";
}
