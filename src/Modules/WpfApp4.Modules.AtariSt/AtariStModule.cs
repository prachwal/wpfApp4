using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.AtariSt.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.AtariSt;

public sealed class AtariStModule : IAppModule
{
    public const string ModuleId = "atarist";
    public string Id => ModuleId;
    public string Name => "Atari ST";
    public int Order => 64;
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configuration);
        services.AddScoped<AtariStEmulatorSession>();
        services.AddScoped<AtariStViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<AtariStViewModel>());
    }
    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new ModuleNavigationDescriptor(ModuleId, "Nav_AtariSt", "\uE7FC", typeof(AtariStViewModel), Order)];
    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.AtariSt;component/Resources/AtariStTemplates.xaml", UriKind.Absolute)];
    }
    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry); ArgumentNullException.ThrowIfNull(services);
        var localization = services.GetRequiredService<ILocalizationService>();
        var navigation = services.GetRequiredService<INavigationService>();
        var title = localization.GetString("Nav_AtariSt");
        commandRegistry.Register(new CommandPaletteItem("nav.atarist", title == "Nav_AtariSt" ? "Atari ST" : title,
            localization.GetString("Cmd_CategoryNavigation"), string.Empty, async () => await navigation.NavigateToAsync<AtariStViewModel>()));
    }
}
