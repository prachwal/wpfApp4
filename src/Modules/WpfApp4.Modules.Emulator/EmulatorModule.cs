using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
            () => navigationService.NavigateTo<EmulatorViewModel>()));
    }
}
