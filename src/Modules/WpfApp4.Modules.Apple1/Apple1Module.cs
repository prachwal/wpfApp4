using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Apple1.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple1;

public sealed class Apple1Module : MachineModuleBase
{
    public const string ModuleId = "apple1";

    public Apple1Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Apple1",
                Order: 64,
                Glyph: "\uEEA1", // CPU
                BadgeCaption: "A1",
                BadgeBackground: "#7A4A24",
                BadgeForeground: "#FFF1D6",
                BadgeCaptionSize: 15,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Apple1;component/Resources/Apple1Badge.xaml"),
            typeof(Apple1EmulatorSession), typeof(Apple1ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "Apple I";
}
