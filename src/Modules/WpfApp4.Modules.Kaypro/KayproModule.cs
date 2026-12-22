using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Kaypro.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Kaypro;

public sealed class KayproModule : MachineModuleBase
{
    public const string ModuleId = "kaypro";

    public KayproModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Kaypro",
                Order: 61,
                Glyph: "\uE7F8", // DeviceLaptopNoPic
                BadgeCaption: "KP",
                BadgeBackground: "#56656F",
                BadgeCaptionSize: 10,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Kaypro;component/Resources/KayproBadge.xaml"),
            typeof(KayproEmulatorSession), typeof(KayproViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorConfigurationController))
    {
    }

    public override string Name => "Kaypro II / 4";
}
