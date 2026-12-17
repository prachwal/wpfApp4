using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Apple2e.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple2e;

public sealed class Apple2eModule : MachineModuleBase
{
    public const string ModuleId = "apple2e";

    public Apple2eModule()
        : base(new MachinePresentation(ModuleId, "Nav_Apple2e", Order: 65, Glyph: "\uE765",
                BadgeCaption: "IIe", BadgeBackground: "#D6C9A6", BadgeForeground: "#28251D"),
            typeof(Apple2eEmulatorSession), typeof(Apple2eViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCopyExpansions), typeof(IEmulatorJoystickController),
            typeof(IEmulatorFirmwareController), typeof(IEmulatorDiskDrives),
            typeof(IEmulatorPrinterController), typeof(IEmulatorPrinterNotifications),
            typeof(IEmulatorSerialHost), typeof(IEmulatorHardDiskController))
    {
    }

    public override string Name => "Apple IIe";

    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        base.RegisterServices(services, configuration);
        services.AddScoped<MachineCopy>();
        services.AddExpansions(Apple2eExpansions.All);
    }
}
