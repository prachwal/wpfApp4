using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.ZxSpectrum;

public sealed class ZxSpectrumModule : IAppModule
{
    public const string ModuleId = "zxspectrum";

    public string Id => ModuleId;

    public string Name => "ZX Spectrum";

    public int Order => 60;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // One per machine on the start page; see MachineInstances.
        services.AddScoped<ZxSpectrumEmulatorSession>();
        services.AddScoped<ZxSpectrumViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(sp => sp.GetRequiredService<ZxSpectrumViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_ZxSpectrum", "\uE7F8", typeof(ZxSpectrumViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        return [new Uri("pack://application:,,,/WpfApp4.Modules.ZxSpectrum;component/Resources/ZxSpectrumTemplates.xaml", UriKind.Absolute)];
    }

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.zxspectrum",
            localizationService.GetString("Cmd_GoZxSpectrum"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+0",
            async () => await navigationService.NavigateToAsync<ZxSpectrumViewModel>()));
    }
}
