using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Console68000.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Console68000;

public sealed class Console68000Module : MachineModuleBase
{
    public const string ModuleId = "console68000";

    public Console68000Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Console68000",
                Order: 63,
                Glyph: "\uEEA1", // CPU
                BadgeCaption: "68000",
                BadgeBackground: "#2B4C7A",
                BadgeCaptionSize: 8.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Console68000;component/Resources/Console68000Badge.xaml"),
            typeof(Console68000EmulatorSession), typeof(Console68000ViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "68000 Console";
}
