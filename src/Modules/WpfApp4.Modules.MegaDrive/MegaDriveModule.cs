using WpfApp4.Modules.MegaDrive.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.MegaDrive;

public sealed class MegaDriveModule : MachineModuleBase
{
    public const string ModuleId = "megadrive";

    public MegaDriveModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_MegaDrive",
                Order: 67,
                Glyph: "\uE7FC", // Game
                BadgeCaption: "MD",
                BadgeBackground: "#111315",
                BadgeForeground: "#2FA0E8",
                Accents:
                [
                    new BadgeAccent("#2FA0E8"),
                    new BadgeAccent("#7E848C", Top: 24.5),
                ]),
            typeof(MegaDriveEmulatorSession), typeof(MegaDriveViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController))
    {
    }

    public override string Name => "Sega Mega Drive";
}
