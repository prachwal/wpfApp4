using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Logging;
using WpfApp4.Services.Mcp;
using WpfApp4.Services.Modules;
using WpfApp4.ViewModels;
using WpfApp4.Views;
using WpfApp4.Views.Dialogs;

namespace WpfApp4.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddAppConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .Validate(options => options.MaxRecentFiles > 0, "App:MaxRecentFiles must be greater than 0.")
            .Validate(options => options.Logging.RetentionDays >= 0, "App:Logging:RetentionDays must be 0 or greater.")
            .Validate(
                options => options.McpServer.Port is >= McpServerOptions.MinPort and <= McpServerOptions.MaxPort,
                $"App:McpServer:Port must be between {McpServerOptions.MinPort} and {McpServerOptions.MaxPort}.")
            .Validate(
                options => options.McpServer.MaxLogEntriesPerRequest is >= 1 and <= 5000,
                "App:McpServer:MaxLogEntriesPerRequest must be between 1 and 5000.")
            .ValidateOnStart();

        return services;
    }

    public static ILoggingBuilder AddAppLogging(this ILoggingBuilder logging, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(logging);
        ArgumentNullException.ThrowIfNull(configuration);

        logging.AddConfiguration(configuration.GetSection("Logging"));
        logging.AddFileLogger();
        return logging;
    }

    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Configure<HostOptions>(options =>
        {
            options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
            options.ShutdownTimeout = TimeSpan.FromSeconds(5);
        });

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IDispatcherService, WpfDispatcherService>();
        services.AddSingleton<IAppVersionProvider, AppVersionProvider>();
        services.AddSingleton<IUserSettingsService, JsonUserSettingsService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<MachineInstances>();
        services.AddSingleton<IViewModelResolver, MachineViewModelResolver>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, FluentDialogService>();
        services.AddSingleton<IFileDialogService, WpfFileDialogService>();
        services.AddSingleton<IClipboardService, WpfClipboardService>();
        services.AddSingleton<IShellService, WindowsShellService>();
        services.AddSingleton<IWindowStateService, WindowStateService>();
        services.AddSingleton<IWindowFullscreenService, WindowFullscreenService>();
        services.AddSingleton<IPrintoutFullScreenService, PrintoutFullScreenService>();
        services.AddSingleton<Func<DialogViewModel, FluentDialogWindow>>(
            _ => viewModel => new FluentDialogWindow { DataContext = viewModel });
        services.TryAddSingleton<IModuleCatalog>(ModuleCatalog.Empty);

        return services;
    }

    public static IServiceCollection AddDesktopServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IBackgroundTaskService, BackgroundTaskService>();
        services.AddSingleton<ILogReaderService, FileLogReaderService>();
        services.AddSingleton<IRecentFilesService, RecentFilesService>();
        services.AddSingleton<ISingleInstanceService, SingleInstanceService>();
        services.AddSingleton<ITrayIconService, TrayIconService>();
        services.AddSingleton<ICommandRegistry, CommandRegistry>();
        services.AddSingleton<AutoSaveService>();
        services.AddSingleton<IAutoSaveService>(sp => sp.GetRequiredService<AutoSaveService>());
        services.AddHostedService(sp => sp.GetRequiredService<AutoSaveService>());
        services.AddSingleton<McpServerHostedService>();
        services.AddSingleton<IMcpServerService>(sp => sp.GetRequiredService<McpServerHostedService>());
        services.AddHostedService(sp => sp.GetRequiredService<McpServerHostedService>());

        return services;
    }

    public static IServiceCollection AddModules(
        this IServiceCollection services,
        IModuleCatalog moduleCatalog,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(moduleCatalog);

        // Machine presentation data, collected from the modules that carry a profile.
        services.AddSingleton<IMachineCatalog>(new MachineCatalog(
            moduleCatalog.LoadedModules
                .OfType<MachineModuleBase>()
                .Select(module => module.Presentation)
                .Where(profile => profile is not null)
                .Select(profile => profile!)));

        foreach (IAppModule module in moduleCatalog.LoadedModules)
        {
            module.RegisterServices(services, configuration);
        }

        // The user's configuration profiles (one file each) next to the built-in presets from every loaded module. Nothing is read until it is asked for.
        string configurationsDirectory = configuration["Emulation:ConfigurationsDirectory"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "configurations");
        services.TryAddSingleton(sp => new ConfigurationStore(
            sp.GetServices<ConfigurationCatalog>().SelectMany(catalog => catalog.Presets),
            configurationsDirectory,
            sp.GetService<ILogger<ConfigurationStore>>()));
        services.TryAddSingleton<IConfigurationStore>(sp => sp.GetRequiredService<ConfigurationStore>());

        return services;
    }

    public static IServiceCollection AddPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();

        return services;
    }
}
