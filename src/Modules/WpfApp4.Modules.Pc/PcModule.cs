using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Pc;

public sealed class PcModule : MachineModuleBase
{
    public const string ModuleId = PcExpansions.MachineId;

    public PcModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_Pc",
                Order: 71,
                Glyph: "\uE7FB", // DeviceMonitorNoPic
                BadgeCaption: "PC",
                BadgeBackground: "#CFC9BB",
                BadgeForeground: "#1F5FBF",
                Accents:
                [
                    new BadgeAccent("#20242A"),
                    new BadgeAccent("#8A8478", X: 4, Width: 14, Top: 24.5),
                ]),
            typeof(PcEmulatorSession), typeof(PcViewModel),
            typeof(IEmulatorRuntimeController))
    {
    }

    public override string Name => "IBM PC";


    public override void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        base.RegisterServices(services, configuration);
        services.AddExpansions(PcExpansions.All);
        // The host (MCP machine_configure) describes the catalog from here; the type is shared, the data is the module's.
        services.TryAddSingleton(PcModuleConfigurations.Catalog);
        string verificationDirectory = configuration["Emulation:ProfileVerificationDirectory"] is { Length: > 0 } verificationPath
            ? verificationPath
            : FindVerificationDirectory();
        services.TryAddSingleton<IProfileVerificationService>(new PcProfileVerificationService(verificationDirectory));

        // The user's configuration profiles (one file each) next to the built-in presets of the PC boards. Nothing is read until it is asked for.
        string directory = configuration["Emulation:ConfigurationsDirectory"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "configurations");
        services.TryAddSingleton(sp => new ConfigurationStore(PcModuleConfigurations.Catalog.Presets, directory, sp.GetService<ILogger<ConfigurationStore>>()));
        services.TryAddSingleton<IConfigurationStore>(sp => sp.GetRequiredService<ConfigurationStore>());
    }

    private static string FindVerificationDirectory()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            string directory = Path.Combine(current.FullName, "machines", "verification");
            if (Directory.Exists(directory)) return directory;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "profile-verification");
    }

    public override void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.pc",
            localizationService.GetString("Cmd_GoPc"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<PcViewModel>()));
    }
}
