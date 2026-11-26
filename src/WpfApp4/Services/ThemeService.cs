using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace WpfApp4.Services;

public sealed partial class ThemeService : IThemeService
{
    private readonly IDispatcherService _dispatcherService;
    private readonly ILogger<ThemeService> _logger;

    [ActivatorUtilitiesConstructor]
    public ThemeService(IDispatcherService dispatcherService, ILogger<ThemeService> logger)
    {
        ArgumentNullException.ThrowIfNull(dispatcherService);
        ArgumentNullException.ThrowIfNull(logger);

        _dispatcherService = dispatcherService;
        _logger = logger;
    }

    public ThemeService()
        : this(new WpfDispatcherService(), NullLogger<ThemeService>.Instance)
    {
    }

    public AppTheme CurrentTheme { get; private set; } = AppTheme.System;

    public event EventHandler<AppTheme>? ThemeChanged;

    public void ApplyTheme(AppTheme theme)
    {
        CurrentTheme = theme;

        if (Application.Current is not null)
        {
            _ = _dispatcherService.InvokeAsync(() =>
            {
                if (Application.Current is not null)
                {
                    Application.Current.ThemeMode = theme switch
                    {
                        AppTheme.Light => ThemeMode.Light,
                        AppTheme.Dark => ThemeMode.Dark,
                        _ => ThemeMode.System
                    };
                }
            });
        }

        LogThemeApplied(_logger, theme);
        ThemeChanged?.Invoke(this, theme);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied application theme '{Theme}'.")]
    private static partial void LogThemeApplied(ILogger logger, AppTheme theme);
}
