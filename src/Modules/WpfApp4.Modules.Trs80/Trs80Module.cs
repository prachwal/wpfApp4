using WpfApp4.Modules.Trs80.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Trs80;

public sealed class Trs80Module : MachineModuleBase
{
    public const string ModuleId = "trs80";

    public Trs80Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Trs80",
                Order: 66,
                Glyph: "\uE765", // KeyboardClassic
                BadgeCaption: "TRS",
                BadgeBackground: "#9EA3A8",
                BadgeCaptionSize: 9.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Trs80;component/Resources/Trs80Badge.xaml"),
            typeof(Trs80EmulatorSession), typeof(Trs80ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "TRS-80 Model I";
}
