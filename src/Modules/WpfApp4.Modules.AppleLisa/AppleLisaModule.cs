using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.AppleLisa;

public sealed class AppleLisaModule : IAppModule
{
    public const string ModuleId = "applelisa";
    public string Id => ModuleId;
    public string Name => "Apple Lisa";
    public int Order => 68;
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<AppleLisaEmulatorSession>();
        services.AddScoped<AppleLisaViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<AppleLisaViewModel>());
    }
    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [new(ModuleId, "Nav_AppleLisa", "", typeof(AppleLisaViewModel), Order)];
    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.AppleLisa;component/Resources/AppleLisaTemplates.xaml", UriKind.Absolute)];
    }
    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry); ArgumentNullException.ThrowIfNull(services);
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        INavigationService navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.applelisa", localization.GetString("Nav_AppleLisa"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<AppleLisaViewModel>()));
    }
}
