using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.DependencyInjection;
using WpfApp4.Services;
using WpfApp4.Views;

namespace WpfApp4;

public sealed partial class App : Application, IDisposable
{
    private readonly IHost _host;
    private bool _disposed;
    private bool _startupCompleted;

    public App()
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();

        builder.Configuration
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);

        builder.Logging.AddAppLogging(builder.Configuration);

        builder.Services
            .AddAppConfiguration(builder.Configuration)
            .AddCoreServices()
            .AddDesktopServices()
            .AddPresentation();

        _host = builder.Build();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegisterExceptionHandlers();

        ILogger<App> logger = _host.Services.GetRequiredService<ILogger<App>>();
        IAppVersionProvider versionProvider = _host.Services.GetRequiredService<IAppVersionProvider>();
        AppOptions appOptions = _host.Services.GetRequiredService<IOptions<AppOptions>>().Value;

        if (appOptions.EnableSingleInstance)
        {
            ISingleInstanceService singleInstanceService = _host.Services.GetRequiredService<ISingleInstanceService>();
            if (!singleInstanceService.TryAcquirePrimary(e.Args))
            {
                LogSecondaryInstanceExiting(logger, versionProvider.InformationalVersion);
                Shutdown();
                return;
            }

            singleInstanceService.SecondInstanceActivated += OnSecondInstanceActivated;
            singleInstanceService.StartListening();
        }

        IUserSettingsService userSettingsService = _host.Services.GetRequiredService<IUserSettingsService>();
        UserSettings loadedSettings = await userSettingsService.LoadAsync().ConfigureAwait(true);

        ILocalizationService localizationService = _host.Services.GetRequiredService<ILocalizationService>();
        localizationService.SetLanguage(loadedSettings.Language);

        IThemeService themeService = _host.Services.GetRequiredService<IThemeService>();
        themeService.ApplyTheme(loadedSettings.Theme);

        await _host.StartAsync().ConfigureAwait(true);

        LogApplicationStarted(
            logger,
            versionProvider.InformationalVersion,
            appOptions.EnableSingleInstance,
            themeService.CurrentTheme,
            localizationService.CurrentCulture.Name);

        MainWindow mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
        _startupCompleted = true;
    }

    private void OnSecondInstanceActivated(object? sender, IReadOnlyList<string> args)
    {
        IDispatcherService dispatcherService = _host.Services.GetRequiredService<IDispatcherService>();
        _ = dispatcherService.InvokeAsync(() =>
        {
            if (MainWindow is not { } window)
            {
                return;
            }

            window.Show();
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
            _host.Services.GetRequiredService<ITrayIconService>().Hide();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ILogger<App> logger = _host.Services.GetRequiredService<ILogger<App>>();
        LogHostStopping(logger);

        try
        {
            _host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            LogHostStopped(logger);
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

            try
            {
                IDialogService dialogService = _host.Services.GetRequiredService<IDialogService>();
                dialogService.ShowError(
                    localizationService.GetString("App_ErrorDialogTitle"),
                    localizationService.Format("App_ErrorDialogMessageFormat", args.Exception.Message),
                    args.Exception.ToString(),
                    showOpenLogsButton: true);
            }
            catch (Exception dialogEx) when (dialogEx is not OutOfMemoryException)
            {
                LogErrorDialogFallbackFailed(logger, dialogEx);
                MessageBox.Show(
                    localizationService.Format("App_ErrorDialogMessageFormat", args.Exception.Message),
                    localizationService.GetString("App_ErrorDialogTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            args.Handled = true;
            // Not MainWindow: WPF assigns it to the first window created, even a failed one or the error dialog.
            if (!_startupCompleted)
            {
                Shutdown(1);
            }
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Application started (Version={Version}, SingleInstance={SingleInstanceEnabled}, Theme={Theme}, Language={Language}).")]
    private static partial void LogApplicationStarted(
        ILogger logger,
        string version,
        bool singleInstanceEnabled,
        AppTheme theme,
        string language);

    [LoggerMessage(Level = LogLevel.Information, Message = "Secondary instance forwarded arguments and is exiting (Version={Version}).")]
    private static partial void LogSecondaryInstanceExiting(ILogger logger, string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping application host.")]
    private static partial void LogHostStopping(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Application host stopped cleanly.")]
    private static partial void LogHostStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled UI dispatcher exception.")]
    private static partial void LogUnhandledDispatcherException(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fluent error dialog failed; falling back to system MessageBox.")]
    private static partial void LogErrorDialogFallbackFailed(ILogger logger, Exception exception);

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
