using WpfApp4.Modules.Plus4.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Plus4;

public sealed class Plus4Module : MachineModuleBase
{
    public const string ModuleId = "plus4";

    public Plus4Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Plus4",
                Order: 68,
                Glyph: "\uE765", // KeyboardClassic
                BadgeCaption: "+4",
                BadgeBackground: "#35363A",
                BadgeCaptionSize: 17,
                Accents:
                [
                    new BadgeAccent("#B9BBC0", X: 4, Width: 4.5, Top: 23, Height: 4),
                    new BadgeAccent("#B9BBC0", X: 10, Width: 4.5, Top: 23, Height: 4),
                    new BadgeAccent("#B9BBC0", X: 16, Width: 4.5, Top: 23, Height: 4),
                    new BadgeAccent("#B9BBC0", X: 22, Width: 4.5, Top: 23, Height: 4),
                ]),
            typeof(Plus4EmulatorSession), typeof(Plus4ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "Commodore Plus/4";
}
