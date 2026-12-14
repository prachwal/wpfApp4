using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Zx81.Services;
using WpfApp4.Modules.Zx81.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx81;

public sealed class Zx81Module : MachineModuleBase
{
    public const string ModuleId = "zx81";

    public Zx81Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Zx81",
                Order: 62,
                Glyph: "\uE7F4",
                BadgeCaption: "ZX81",
                BadgeBackground: "#111111",
                BadgeForeground: "#FFFFFF",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Zx81;component/Resources/Zx81Badge.xaml"),
            typeof(Zx81EmulatorSession), typeof(Zx81ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorStateController), typeof(IEmulatorDebuggerController),
            typeof(IEmulatorCaptureController), typeof(IEmulatorDisplayOptions),
            typeof(IEmulatorOnScreenKeyboard))
    {
    }

    public override string Name => "Sinclair ZX81";
}
