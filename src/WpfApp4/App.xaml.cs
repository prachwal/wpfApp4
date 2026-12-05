using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.DependencyInjection;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Logging;
using WpfApp4.Services.Modules;
using WpfApp4.Views;

namespace WpfApp4;

public sealed partial class App : Application, IDisposable
{
    private IHost? _host;
    private Action<string, string>? _mediaConflictHandler;
    private ISingleInstanceService? _singleInstanceService;
    private bool _singleInstanceSubscribed;
    private bool _exceptionHandlersRegistered;
    private bool _hostStarted;
    private bool _disposed;
    private bool _startupCompleted;
    private int _isShowingErrorDialog;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegisterExceptionHandlers();

        try
        {
            _host = BuildHost();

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

                _singleInstanceService = singleInstanceService;
                singleInstanceService.SecondInstanceActivated += OnSecondInstanceActivated;
                _singleInstanceSubscribed = true;
                singleInstanceService.StartListening();
            }

            IUserSettingsService userSettingsService = _host.Services.GetRequiredService<IUserSettingsService>();
            UserSettings loadedSettings = await userSettingsService.LoadAsync().ConfigureAwait(true);

            ILocalizationService localizationService = _host.Services.GetRequiredService<ILocalizationService>();
            localizationService.SetLanguage(loadedSettings.Language);

            IThemeService themeService = _host.Services.GetRequiredService<IThemeService>();
            themeService.ApplyTheme(loadedSettings.Theme);

            IModuleCatalog moduleCatalog = _host.Services.GetRequiredService<IModuleCatalog>();
            LogModuleCatalogStatus(logger, moduleCatalog);
            MergeModuleResourceDictionaries(moduleCatalog, logger);

            await _host.StartAsync().ConfigureAwait(true);
            _hostStarted = true;

            LogApplicationStarted(
                logger,
                versionProvider.InformationalVersion,
                appOptions.EnableSingleInstance,
                themeService.CurrentTheme,
                localizationService.CurrentCulture.Name);

            // The printout of a machine can fill the screen in a window of its own.
            WpfApp4.ViewModels.PrintoutPreviewViewModel.FullScreenOpener = WpfApp4.Views.PrintoutFullScreen.Open;
            WindowFullscreenService.Current = _host.Services.GetRequiredService<IWindowFullscreenService>();

            MainWindow mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();
            _mediaConflictHandler = ReportMediaConflict(_host.Services);
            MediaFileVersion.ChangedOutside += _mediaConflictHandler;
            _startupCompleted = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            HandleStartupFailure(ex);
        }
    }

    // A drive found its file changed by someone else and moved to a new one; the user must know where the data goes.
    private static Action<string, string> ReportMediaConflict(IServiceProvider services)
    {
        INotificationService notifications = services.GetRequiredService<INotificationService>();
        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();
        ILogger<App> logger = services.GetRequiredService<ILogger<App>>();
        return (changed, written) =>
        {
            LogMediaConflict(logger, changed, written);
            _ = notifications.ShowWarning(
                localization.GetString("Media_ConflictTitle"),
                localization.Format("Media_ConflictFormat", System.IO.Path.GetFileName(changed), System.IO.Path.GetFileName(written)),
                duration: TimeSpan.FromMinutes(2));
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media file '{Changed}' changed outside the machine; it now writes to '{Written}'.")]
    private static partial void LogMediaConflict(ILogger logger, string changed, string written);

    private static IHost BuildHost()
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();

        builder.Configuration
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);

        builder.Logging.AddAppLogging(builder.Configuration);

        ModuleCatalog moduleCatalog = ModuleLoader.LoadModules(builder.Configuration);

        builder.Services
            .AddAppConfiguration(builder.Configuration)
            .AddCoreServices()
            .AddDesktopServices()
            .AddModules(moduleCatalog, builder.Configuration)
            .AddPresentation();

        return builder.Build();
    }

    private void OnSecondInstanceActivated(object? sender, IReadOnlyList<string> args)
    {
        if (_disposed || _host is not { } host)
        {
            return;
        }

        IDispatcherService dispatcherService = host.Services.GetRequiredService<IDispatcherService>();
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
            host.Services.GetRequiredService<ITrayIconService>().Hide();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceService is not null && _singleInstanceSubscribed)
        {
            _singleInstanceService.SecondInstanceActivated -= OnSecondInstanceActivated;
            _singleInstanceSubscribed = false;
        }

        ILogger<App>? logger = TryGetLogger();

        try
        {
            if (_host is not null && _hostStarted)
            {
                if (logger is not null)
                {
                    LogHostStopping(logger);
                }

                try
                {
                    _host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    if (logger is not null)
                    {
                        LogHostStopped(logger);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (logger is not null)
                    {
                        LogHostStopFailed(logger, ex);
                    }
                    else
                    {
                        _ = BootstrapCrashLogger.TryWriteCrashLog(ex);
                    }
                }
            }
        }
        finally
        {
            // Machines first: they save on the way out and still need the services the host disposes.
            _host?.Services.GetService<MachineInstances>()?.Dispose();
            if (_mediaConflictHandler is not null)
            {
                MediaFileVersion.ChangedOutside -= _mediaConflictHandler;
            }
            Dispose();
            base.OnExit(e);
        }
    }

    private void RegisterExceptionHandlers()
    {
        if (_exceptionHandlersRegistered)
        {
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _exceptionHandlersRegistered = true;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        ILogger<App>? logger = TryGetLogger();
        if (logger is not null)
        {
            LogUnhandledDispatcherException(logger, args.Exception);
        }
        else
        {
            _ = BootstrapCrashLogger.TryWriteCrashLog(args.Exception);
        }

        ShowErrorDialogWithReentrancyGuard(args.Exception, logger);

        args.Handled = true;
        // Not MainWindow: WPF assigns it to the first window created, even a failed one or the error dialog.
        if (!_startupCompleted)
        {
            Shutdown(1);
        }
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is not Exception exception)
        {
            return;
        }

        if (TryGetLogger() is { } logger)
        {
            LogUnhandledAppDomainException(logger, args.IsTerminating, exception);
        }
        else
        {
            _ = BootstrapCrashLogger.TryWriteCrashLog(exception);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        if (TryGetLogger() is { } logger)
        {
            LogUnobservedTaskException(logger, args.Exception);
        }
        else
        {
            _ = BootstrapCrashLogger.TryWriteCrashLog(args.Exception);
        }

        args.SetObserved();
    }

    private void HandleStartupFailure(Exception ex)
    {
        ILogger<App>? logger = TryGetLogger();
        if (logger is not null)
        {
            LogStartupFailed(logger, ex);
        }

        _ = BootstrapCrashLogger.TryWriteCrashLog(ex);
        ShowErrorDialogWithReentrancyGuard(ex, logger);
        Shutdown(1);
    }

    private void ShowErrorDialogWithReentrancyGuard(Exception exception, ILogger<App>? logger)
    {
        if (Interlocked.CompareExchange(ref _isShowingErrorDialog, 1, 0) != 0)
        {
            if (logger is not null)
            {
                LogErrorDialogAlreadyOpen(logger);
            }

            return;
        }

        try
        {
            ShowErrorDialog(exception, logger);
        }
        finally
        {
            Volatile.Write(ref _isShowingErrorDialog, 0);
        }
    }

    private void ShowErrorDialog(Exception exception, ILogger<App>? logger)
    {
        (string title, string message) = ResolveErrorDialogText(exception);

        if (!_disposed && _host is { } host)
        {
            try
            {
                IDialogService dialogService = host.Services.GetRequiredService<IDialogService>();
                dialogService.ShowError(
                    title,
                    message,
                    exception.ToString(),
                    showOpenLogsButton: true);
                return;
            }
            catch (Exception dialogEx) when (dialogEx is not OutOfMemoryException)
            {
                if (logger is not null)
                {
                    LogErrorDialogFallbackFailed(logger, dialogEx);
                }
            }
        }

        MessageBox.Show(
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private (string Title, string Message) ResolveErrorDialogText(Exception exception)
    {
        if (!_disposed && _host is { } host)
        {
            try
            {
                ILocalizationService localizationService = host.Services.GetRequiredService<ILocalizationService>();
                return (
                    localizationService.GetString("App_ErrorDialogTitle"),
                    localizationService.Format("App_ErrorDialogMessageFormat", exception.Message));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Fall through to safe English fallback if localization cannot be resolved.
            }
        }

        return (
            "Application Error",
            $"An unexpected application error occurred:{Environment.NewLine}{Environment.NewLine}{exception.Message}");
    }

    private ILogger<App>? TryGetLogger()
    {
        if (_disposed || _host is null)
        {
            return null;
        }

        try
        {
            return _host.Services.GetService<ILogger<App>>();
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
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

    [LoggerMessage(Level = LogLevel.Critical, Message = "Application startup failed.")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping application host.")]
    private static partial void LogHostStopping(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Application host stopped cleanly.")]
    private static partial void LogHostStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application host failed to stop cleanly.")]
    private static partial void LogHostStopFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled UI dispatcher exception.")]
    private static partial void LogUnhandledDispatcherException(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error dialog is already open; suppressing duplicate modal dialog.")]
    private static partial void LogErrorDialogAlreadyOpen(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fluent error dialog failed; falling back to system MessageBox.")]
    private static partial void LogErrorDialogFallbackFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled AppDomain exception (IsTerminating={IsTerminating}).")]
    private static partial void LogUnhandledAppDomainException(ILogger logger, bool isTerminating, Exception exception);

    private void MergeModuleResourceDictionaries(IModuleCatalog moduleCatalog, ILogger logger)
    {
        foreach (IAppModule module in moduleCatalog.LoadedModules)
        {
            foreach (Uri uri in module.GetResourceDictionaryUris())
            {
                try
                {
                    ResourceDictionary dictionary = new() { Source = uri };
                    Resources.MergedDictionaries.Add(dictionary);
                    LogModuleResourceMerged(logger, module.Id, uri);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogModuleResourceMergeFailed(logger, module.Id, uri, ex);
                }
            }
        }
    }

    private static void LogModuleCatalogStatus(ILogger logger, IModuleCatalog moduleCatalog)
    {
        LogModulesSummary(logger, moduleCatalog.LoadedModules.Count, moduleCatalog.Entries.Count);

        foreach (LoadedModuleInfo entry in moduleCatalog.Entries)
        {
            if (!entry.IsLoaded && !string.IsNullOrWhiteSpace(entry.ErrorMessage))
            {
                LogModuleEntryError(logger, entry.Id, entry.AssemblyPath, entry.ErrorMessage);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Module catalog initialized (Loaded={LoadedCount}, TotalEntries={TotalEntries}).")]
    private static partial void LogModulesSummary(ILogger logger, int loadedCount, int totalEntries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module '{ModuleId}' failed to load from '{AssemblyPath}': {ErrorMessage}")]
    private static partial void LogModuleEntryError(ILogger logger, string moduleId, string assemblyPath, string errorMessage);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Merged resource dictionary '{Uri}' from module '{ModuleId}'.")]
    private static partial void LogModuleResourceMerged(ILogger logger, string moduleId, Uri uri);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to merge resource dictionary '{Uri}' from module '{ModuleId}'.")]
    private static partial void LogModuleResourceMergeFailed(ILogger logger, string moduleId, Uri uri, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unobserved task exception.")]
    private static partial void LogUnobservedTaskException(ILogger logger, Exception exception);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_exceptionHandlersRegistered)
        {
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            _exceptionHandlersRegistered = false;
        }

        _host?.Dispose();
    }
}
