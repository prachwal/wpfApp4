using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.Views;

namespace WpfApp4;

public sealed partial class App : Application, IDisposable
{
    private readonly IHost _host;
    private bool _disposed;

    public App()
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();

        builder.Configuration
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);

        ConfigureServices(builder.Services, builder.Configuration);

        _host = builder.Build();
    }

    private static void ConfigureServices(IServiceCollection services, ConfigurationManager configuration)
    {
        services.Configure<AppOptions>(configuration.GetSection(AppOptions.SectionName));

        // Services
        services.AddSingleton<IAppVersionProvider, AppVersionProvider>();
        services.AddSingleton<IUserSettingsService, JsonUserSettingsService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<INavigationService, NavigationService>();

        // ViewModels
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<SettingsViewModel>();

        // Views
        services.AddSingleton<MainWindow>();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        RegisterExceptionHandlers();

        await _host.StartAsync().ConfigureAwait(true);

        IUserSettingsService userSettingsService = _host.Services.GetRequiredService<IUserSettingsService>();
        UserSettings loadedSettings = await userSettingsService.LoadAsync().ConfigureAwait(true);

        ILocalizationService localizationService = _host.Services.GetRequiredService<ILocalizationService>();
        localizationService.SetLanguage(loadedSettings.Language);

        IThemeService themeService = _host.Services.GetRequiredService<IThemeService>();
        themeService.ApplyTheme(loadedSettings.Theme);

        MainWindow mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            await _host.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        }
        finally
        {
            Dispose();
            base.OnExit(e);
        }
    }

    private void RegisterExceptionHandlers()
    {
        ILogger<App> logger = _host.Services.GetRequiredService<ILogger<App>>();
        ILocalizationService localizationService = _host.Services.GetRequiredService<ILocalizationService>();

        DispatcherUnhandledException += (_, args) =>
        {
            LogUnhandledDispatcherException(logger, args.Exception);
            MessageBox.Show(
                localizationService.Format("App_ErrorDialogMessageFormat", args.Exception.Message),
                localizationService.GetString("App_ErrorDialogTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                LogUnhandledAppDomainException(logger, args.IsTerminating, exception);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogUnobservedTaskException(logger, args.Exception);
            args.SetObserved();
        };
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled UI dispatcher exception.")]
    private static partial void LogUnhandledDispatcherException(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled AppDomain exception (IsTerminating={IsTerminating}).")]
    private static partial void LogUnhandledAppDomainException(ILogger logger, bool isTerminating, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unobserved task exception.")]
    private static partial void LogUnobservedTaskException(ILogger logger, Exception exception);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _host.Dispose();
        _disposed = true;
    }
}
