using WpfApp4.Modules.Nes.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Nes;

public sealed class NesModule : MachineModuleBase
{
    public const string ModuleId = "nes";

    public NesModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Nes",
                Order: 69,
                Glyph: "\uE7FC", // Game
                BadgeCaption: "NES",
                BadgeBackground: "#D8D5CF",
                BadgeForeground: "#B02318",
                Accents:
                [
                    new BadgeAccent("#8A8782"),
                    new BadgeAccent("#B02318", Top: 24.5),
                ]),
            typeof(NesEmulatorSession), typeof(NesViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController),
            typeof(IEmulatorJoystickController), typeof(IEmulatorNesController))
    {
    }

    public override string Name => "Nintendo Entertainment System";
}
