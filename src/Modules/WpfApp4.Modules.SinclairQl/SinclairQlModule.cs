using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.SinclairQl;

public sealed class SinclairQlModule : IAppModule
{
    public const string ModuleId = "sinclairql";
    public string Id => ModuleId;
    public string Name => "Sinclair QL";
    public int Order => 64;
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<SinclairQlEmulatorSession>();
        services.AddScoped<SinclairQlViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<SinclairQlViewModel>());
        services.AddScoped<IEmulatorMicrodriveController>(sp => sp.GetRequiredService<SinclairQlEmulatorSession>());
    }
    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [new(ModuleId, "Nav_SinclairQl", "", typeof(SinclairQlViewModel), Order)];
    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.SinclairQl;component/Resources/SinclairQlTemplates.xaml", UriKind.Absolute)];
    }
    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry); ArgumentNullException.ThrowIfNull(services);
        ILocalizationService loc = services.GetRequiredService<ILocalizationService>(); INavigationService nav = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.sinclairql", loc.GetString("Nav_SinclairQl"), loc.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await nav.NavigateToAsync<SinclairQlViewModel>()));
    }
}
