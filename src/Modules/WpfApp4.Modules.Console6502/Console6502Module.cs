using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Console6502.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Console6502;

public sealed class Console6502Module : MachineModuleBase
{
    public const string ModuleId = "console6502";

    public Console6502Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Console6502",
                Order: 63,
                Glyph: "\uEEA1", // CPU
                BadgeCaption: "6502",
                BadgeBackground: "#1D6B46",
                BadgeCaptionSize: 9.5,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Console6502;component/Resources/Console6502Badge.xaml"),
            typeof(Console6502EmulatorSession), typeof(Console6502ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "6502 Console";
}
