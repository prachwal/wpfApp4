using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Pet;

public sealed class PetModule : MachineModuleBase
{
    public const string ModuleId = "pet";

    public PetModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Pet",
                Order: 69,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "PET",
                BadgeBackground: "#C9CDD2",
                BadgeForeground: "#4DFF7A",
                BadgeCaptionSize: 9.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Pet;component/Resources/PetBadge.xaml"),
            typeof(PetEmulatorSession), typeof(PetViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "Commodore PET";
}
