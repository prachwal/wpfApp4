using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Pet;

public sealed class PetModule : IAppModule
{
    public const string ModuleId = "pet";

    public string Id => ModuleId;

    public string Name => "Commodore PET";

    public int Order => 69;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<PetEmulatorSession>(_ => new PetEmulatorSession());
        services.AddScoped<PetViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<PetViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Pet", "", typeof(PetViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Pet;component/Resources/PetTemplates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.pet",
            localizationService.GetString("Nav_Pet"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync<PetViewModel>()));
    }
}
