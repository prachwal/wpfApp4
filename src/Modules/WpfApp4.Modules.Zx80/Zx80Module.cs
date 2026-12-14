using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Zx80.Services;
using WpfApp4.Modules.Zx80.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx80;

public sealed class Zx80Module : MachineModuleBase
{
    public const string ModuleId = "zx80";

    public Zx80Module()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Zx80",
                Order: 61,
                Glyph: "\uE7F4",
                BadgeCaption: "ZX",
                BadgeBackground: "#111111",
                BadgeForeground: "#FFFFFF",
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Zx80;component/Resources/Zx80Badge.xaml"),
            typeof(Zx80EmulatorSession), typeof(Zx80ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorStateController), typeof(IEmulatorDebuggerController),
            typeof(IEmulatorCaptureController), typeof(IEmulatorDisplayOptions),
            typeof(IEmulatorOnScreenKeyboard))
    {
    }

    public override string Name => "Sinclair ZX80";
}
