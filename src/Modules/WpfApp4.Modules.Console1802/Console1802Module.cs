using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Console1802.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Console1802;

public sealed class Console1802Module : MachineModuleBase
{
    public const string ModuleId = "console1802";

    public Console1802Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Console1802",
                Order: 63,
                Glyph: "\uEEA1", // CPU
                BadgeCaption: "1802",
                BadgeBackground: "#2B4C7E",
                BadgeCaptionSize: 9.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Console1802;component/Resources/Console1802Badge.xaml"),
            typeof(Console1802EmulatorSession), typeof(Console1802ViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "CDP1802 Console";
}
