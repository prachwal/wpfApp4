using WpfApp4.Modules.Vic20.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Vic20;

public sealed class Vic20Module : MachineModuleBase
{
    public const string ModuleId = "vic20";

    public Vic20Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Vic20",
                Order: 67,
                Glyph: "\uE765", // KeyboardClassic
                BadgeCaption: "VIC",
                BadgeBackground: "#E8E0C8",
                BadgeForeground: "#26303A",
                Accents:
                [
                    new BadgeAccent("#C0392B", X: 5, Width: 7, Top: 21, Height: 5),
                    new BadgeAccent("#2E8B57", X: 11.5, Width: 7, Top: 21, Height: 5),
                    new BadgeAccent("#2563A8", X: 18, Width: 7, Top: 21, Height: 5),
                ]),
            typeof(Vic20EmulatorSession), typeof(Vic20ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "VIC-20";
}
