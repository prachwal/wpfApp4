using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Emulator;

public sealed class EmulatorModule : IAppModule
{
    public const string ModuleId = "emulator";

    public string Id => ModuleId;

    public string Name => "Commodore 64";

    public int Order => 55;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddExpansions(C64Expansions.All); // the MCP tool description lists these ids from the catalog
        // Devices the view model builds by hand (network cards, IEC printers) are in the catalog too, so ids and docs stay complete.
        services.AddSingleton(new ExpansionInfo("c64", "wic64", "WiC64", ExpansionBus.UserPort, McpNote: "WiC64 Wi-Fi, user port"));
        services.AddSingleton(new ExpansionInfo("c64", "rrnet", "RR-Net", ExpansionBus.ExpansionPort, McpNote: "RR-Net Ethernet, expansion port"));
        foreach (ExpansionDefinition<IPrinterExpansionHost> printer in PrinterExpansionViewModel.Definitions<IPrinterExpansionHost>(
                     "c64", ExpansionBus.Iec, [.. PrinterProfiles.For(PrinterTransport.Iec).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))]))
        {
            services.AddSingleton(printer.Info);
        }
        services.TryAddScoped<MachineCopy>();
        services.AddScoped<C64EmulatorSession>();
        services.AddScoped<EmulatorViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<EmulatorViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Emulator", "\uE7FC", typeof(EmulatorViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Emulator;component/Views/EmulatorTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.emulator",
            localizationService.GetString("Cmd_GoEmulator"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+5",
            async () => await navigationService.NavigateToAsync<EmulatorViewModel>()));
    }
}
