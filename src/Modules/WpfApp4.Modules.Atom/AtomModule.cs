using WpfApp4.Modules.Atom.Services;
using WpfApp4.Modules.Atom.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atom;

public sealed class AtomModule : MachineModuleBase
{
    public const string ModuleId = "atom";

    public AtomModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Atom",
                Order: 77,
                Glyph: "\uE7FC",
                BadgeCaption: "ATOM",
                BadgeBackground: "#1B365D",
                BadgeForeground: "#FFFFFF",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Atom;component/Resources/AtomBadge.xaml"),
            typeof(AtomEmulatorSession), typeof(AtomViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorProfileSelector))
    {
    }

    public override string Name => "Acorn Atom";
}
