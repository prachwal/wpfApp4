using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules.Terminal.Connections;
using WpfApp4.Modules.Terminal.Services;
using WpfApp4.Modules.Terminal.ViewModels;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Terminal;

/// <summary>
/// VT100 terminal page. Connections are opened only by the user on the page; MCP can only open the loopback.
/// </summary>
public sealed class TerminalModule : IAppModule
{
    public const string ModuleId = "terminal";

    public string Id => ModuleId;

    public string Name => "VT100 Terminal";

    public int Order => 70;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The SET-UP file sits next to the user settings file.
        services.AddSingleton(provider =>
        {
            string settingsPath = provider.GetRequiredService<IUserSettingsService>().SettingsFilePath;
            string? directory = Path.GetDirectoryName(settingsPath);
            return new TerminalSetupStore(Path.Combine(directory ?? AppContext.BaseDirectory, "terminal-setup.json"));
        });
        services.AddSingleton<ITerminalTcpConnector, SocketTerminalTcpConnector>();
        services.AddSingleton<ITerminalShellLauncher, ConPtyShellLauncher>();
        services.AddSingleton<ITerminalSerialOpener, SerialPortOpener>();
        services.AddSingleton<TerminalViewModel>();
        services.AddSingleton<ITerminalController>(provider => provider.GetRequiredService<TerminalViewModel>());
        services.AddSingleton(new HomeTabDescriptor(ModuleId, "Nav_Terminal", typeof(TerminalViewModel), 70));
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Terminal;component/Views/TerminalTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();
        IModuleCatalog? moduleCatalog = services.GetService<IModuleCatalog>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.terminal",
            localizationService.GetString("Cmd_GoTerminal"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () =>
            {
                IReadOnlyList<ModuleNavigationDescriptor>? homeNav = moduleCatalog?.GetModule("home")?.GetNavigationItems();
                Type? homeType = homeNav is { Count: > 0 } ? homeNav[0].ViewModelType : null;
                if (homeType is not null)
                {
                    await navigationService.NavigateToAsync(homeType, ModuleId).ConfigureAwait(true);
                }
            }));
    }
}
