using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Services;

namespace WpfApp4.Modules.CpuWorkbench;

public sealed class CpuWorkbenchModule : IAppModule
{
    public string Id => "cpuworkbench";
    public string Name => "CPU Workbench";
    public int Order => 74;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<CpuWorkbenchViewModel>();
        services.AddSingleton<ICpuWorkbenchController>(provider => provider.GetRequiredService<CpuWorkbenchViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new ModuleNavigationDescriptor(Id, "Nav_CpuWorkbench", "\uE950", typeof(CpuWorkbenchViewModel), Order)];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
        [new Uri("pack://application:,,,/WpfApp4.Modules.CpuWorkbench;component/Resources/CpuWorkbenchTemplates.xaml", UriKind.Absolute)];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        INavigationService navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem(
            "nav.cpuworkbench", localization.GetString("Nav_CpuWorkbench"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty,
            async () => await navigation.NavigateToAsync<CpuWorkbenchViewModel>()));
    }
}
