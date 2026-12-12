using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.SinclairQl;

public sealed class SinclairQlModule : MachineModuleBase
{
    public const string ModuleId = "sinclairql";

    public SinclairQlModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_SinclairQl",
                Order: 64,
                Glyph: "\uE765", // KeyboardClassic
                BadgeCaption: "QL",
                BadgeBackground: "#141416",
                Accents:
                [
                    new BadgeAccent("#C8102E"),
                    new BadgeAccent("#3A3F45", Top: 24.5),
                ]),
            typeof(SinclairQlEmulatorSession), typeof(SinclairQlViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "Sinclair QL";


    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        base.RegisterServices(services, configuration);
        services.AddScoped<IEmulatorMicrodriveController>(sp => sp.GetRequiredService<SinclairQlEmulatorSession>());
    }
}
