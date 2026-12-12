using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Amiga;

public sealed class AmigaModule : IAppModule
{
    public const string ModuleId = "amiga";
    public string Id => ModuleId;
    public string Name => "Commodore Amiga 500";
    public int Order => 69;
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<AmigaEmulatorSession>(); services.AddScoped<AmigaViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<AmigaViewModel>());
        services.AddScoped<IEmulatorJoystickController>(provider => provider.GetRequiredService<AmigaViewModel>());
    }
    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [new(ModuleId, "Nav_Amiga", "", typeof(AmigaViewModel), Order)];
    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.Amiga;component/Resources/AmigaTemplates.xaml", UriKind.Absolute)];
    }
    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry); ArgumentNullException.ThrowIfNull(services);
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        INavigationService navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.amiga", localization.GetString("Nav_Amiga"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<AmigaViewModel>()));
    }
}
