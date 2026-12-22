using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WpfApp4.Emu.Machines.Cpm;
using WpfApp4.Modules.Cpm.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Cpm;

public sealed class CpmModule : MachineModuleBase
{
    public const string ModuleId = "cpm";

    public CpmModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Cpm",
                Order: 65,
                Glyph: "\uE756", // CommandPrompt
                BadgeCaption: "A>",
                BadgeBackground: "#15110A",
                BadgeForeground: "#FFB000",
                BadgeCaptionSize: 15,
                BadgeOverride: "pack://application:,,,/WpfApp4.Modules.Cpm;component/Resources/CpmBadge.xaml"),
            typeof(CpmEmulatorSession), typeof(CpmViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "CP/M";


    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.TryAddScoped<MachineCopy>();
        services.AddSingleton(CpmConfigurations.Catalog);
        services.AddScoped<CpmEmulatorSession>(sp => new CpmEmulatorSession(
            CpmEmulatorSession.DriveDirectoryFor(sp.GetRequiredService<MachineCopy>().Number, configuration["Emulation:CpmDiskDirectory"])));
        services.AddScoped<CpmViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<CpmViewModel>());
        services.AddScoped<IEmulatorConfigurationController>(sp => sp.GetRequiredService<CpmViewModel>());
    }
}
