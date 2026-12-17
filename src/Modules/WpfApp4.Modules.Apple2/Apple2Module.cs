using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple2;

public sealed class Apple2Module : MachineModuleBase
{
    public const string ModuleId = "apple2";

    public Apple2Module()
        : base(new MachinePresentation(ModuleId, "Nav_Apple2", Order: 64, Glyph: "\uE765",
                BadgeCaption: "II", BadgeBackground: "#D6C9A6", BadgeForeground: "#28251D"),
            typeof(Apple2EmulatorSession), typeof(Apple2ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCopyExpansions), typeof(IEmulatorJoystickController),
            typeof(IEmulatorFirmwareController), typeof(IEmulatorDiskDrives), typeof(IEmulatorPrinterController),
            typeof(IEmulatorPrinterNotifications), typeof(IEmulatorSerialHost), typeof(IEmulatorHardDiskController))
    {
    }

    public override string Name => "Apple II";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddScoped<MachineCopy>();
        services.AddExpansions(Apple2Expansions.All);
    }
}
