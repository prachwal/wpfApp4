using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Nes.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Nes;

public sealed class NesModule : IAppModule
{
    public const string ModuleId = "nes";

    public string Id => ModuleId;
    public string Name => "Nintendo Entertainment System";
    public int Order => 69;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<NesEmulatorSession>();
        services.AddScoped<NesViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<NesViewModel>());
        services.AddScoped<IEmulatorCartridgeController>(provider => provider.GetRequiredService<NesViewModel>());
        services.AddScoped<IEmulatorJoystickController>(provider => provider.GetRequiredService<NesViewModel>());
        services.AddScoped<IEmulatorNesController>(provider => provider.GetRequiredService<NesViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new(ModuleId, "Nav_Nes", "\uE7FC", typeof(NesViewModel), Order)];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Nes;component/Resources/NesTemplates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);
        var localization = services.GetRequiredService<ILocalizationService>();
        var navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.nes", localization.GetString("Nav_Nes"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<NesViewModel>()));
    }
}
