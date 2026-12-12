using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.X68000.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.X68000;

public sealed class X68000Module : IAppModule
{
    public const string ModuleId = "x68000";
    public string Id => ModuleId;
    public string Name => "Sharp X68000";
    public int Order => 70;
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<X68000EmulatorSession>(); services.AddScoped<X68000ViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<X68000ViewModel>());
        services.AddScoped<IEmulatorJoystickController>(provider => provider.GetRequiredService<X68000EmulatorSession>());
    }
    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [new(ModuleId, "Nav_X68000", "", typeof(X68000ViewModel), Order)];
    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.X68000;component/Resources/X68000Templates.xaml", UriKind.Absolute)];
    }
    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry); ArgumentNullException.ThrowIfNull(services);
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        INavigationService navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.x68000", localization.GetString("Nav_X68000"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<X68000ViewModel>()));
    }
}
