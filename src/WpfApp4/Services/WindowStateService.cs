using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;

namespace WpfApp4.Services;

public sealed partial class WindowStateService : IWindowStateService
{
    private readonly IUserSettingsService _userSettingsService;
    private readonly IOptions<AppOptions> _appOptions;
    private readonly ILogger<WindowStateService> _logger;

    public WindowStateService(
        IUserSettingsService userSettingsService,
        IOptions<AppOptions> appOptions,
        ILogger<WindowStateService> logger)
    {
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(appOptions);
        ArgumentNullException.ThrowIfNull(logger);

        _userSettingsService = userSettingsService;
        _appOptions = appOptions;
        _logger = logger;
    }

    public void Restore(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!_appOptions.Value.RememberWindowPlacement)
        {
            return;
        }

        WindowPlacementSettings? placement = _userSettingsService.Current.WindowPlacement;
        if (placement is null)
        {
            return;
        }

        ScreenRect virtualScreen = new(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);

        WindowPlacementSettings clamped = ClampToScreen(placement, virtualScreen);

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = clamped.Left;
        window.Top = clamped.Top;
        window.Width = clamped.Width;
        window.Height = clamped.Height;

        if (clamped.IsMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }

        LogWindowRestored(_logger, clamped.Left, clamped.Top, clamped.Width, clamped.Height, clamped.IsMaximized);
    }

    public async Task SaveAsync(Window window, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!_appOptions.Value.RememberWindowPlacement)
        {
            return;
        }

        WindowPlacementSettings placement = CapturePlacement(window);
        UserSettings updated = _userSettingsService.Current with
        {
            WindowPlacement = placement
        };

        try
        {
            await _userSettingsService.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            LogWindowSaved(_logger, placement.Left, placement.Top, placement.Width, placement.Height, placement.IsMaximized);
        }
        catch (IOException ex)
        {
            LogWindowSaveFailed(_logger, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogWindowSaveFailed(_logger, ex);
        }
    }

    public WindowPlacementSettings ClampToScreen(WindowPlacementSettings placement, ScreenRect virtualScreen)
    {
        ArgumentNullException.ThrowIfNull(placement);

        double rawWidth = double.IsFinite(placement.Width) && placement.Width > 0
            ? placement.Width
            : WindowPlacementSettings.DefaultWidth;
        double rawHeight = double.IsFinite(placement.Height) && placement.Height > 0
            ? placement.Height
            : WindowPlacementSettings.DefaultHeight;

        if (!double.IsFinite(virtualScreen.Width)
            || !double.IsFinite(virtualScreen.Height)
            || !double.IsFinite(virtualScreen.Left)
            || !double.IsFinite(virtualScreen.Top)
            || virtualScreen.Width <= 0
            || virtualScreen.Height <= 0)
        {
            return new WindowPlacementSettings
            {
                Width = Math.Max(rawWidth, WindowPlacementSettings.MinWidth),
                Height = Math.Max(rawHeight, WindowPlacementSettings.MinHeight),
                Left = double.IsFinite(placement.Left) ? placement.Left : 0,
                Top = double.IsFinite(placement.Top) ? placement.Top : 0,
                IsMaximized = placement.IsMaximized
            };
        }

        double maxWidth = Math.Max(1, virtualScreen.Width);
        double maxHeight = Math.Max(1, virtualScreen.Height);
        double minWidth = Math.Min(WindowPlacementSettings.MinWidth, maxWidth);
        double minHeight = Math.Min(WindowPlacementSettings.MinHeight, maxHeight);

        double width = Math.Clamp(rawWidth, minWidth, maxWidth);
        double height = Math.Clamp(rawHeight, minHeight, maxHeight);

        double maxLeft = virtualScreen.Left + Math.Max(0, virtualScreen.Width - width);
        double maxTop = virtualScreen.Top + Math.Max(0, virtualScreen.Height - height);

        double left = double.IsFinite(placement.Left)
            ? Math.Clamp(placement.Left, virtualScreen.Left, maxLeft)
            : virtualScreen.Left + (virtualScreen.Width - width) / 2;

        double top = double.IsFinite(placement.Top)
            ? Math.Clamp(placement.Top, virtualScreen.Top, maxTop)
            : virtualScreen.Top + (virtualScreen.Height - height) / 2;

        return new WindowPlacementSettings
        {
            Width = width,
            Height = height,
            Left = left,
            Top = top,
            IsMaximized = placement.IsMaximized
        };
    }

    private static WindowPlacementSettings CapturePlacement(Window window)
    {
        bool isMaximized = window.WindowState == WindowState.Maximized;
        Rect bounds = window.WindowState == WindowState.Normal
            ? new Rect(
                window.Left,
                window.Top,
                window.ActualWidth > 0 ? window.ActualWidth : window.Width,
                window.ActualHeight > 0 ? window.ActualHeight : window.Height)
            : window.RestoreBounds;

        if (bounds.IsEmpty || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0)
        {
            bounds = new Rect(
                double.IsFinite(window.Left) ? window.Left : 0,
                double.IsFinite(window.Top) ? window.Top : 0,
                double.IsFinite(window.Width) && window.Width > 0 ? window.Width : WindowPlacementSettings.DefaultWidth,
                double.IsFinite(window.Height) && window.Height > 0 ? window.Height : WindowPlacementSettings.DefaultHeight);
        }

        return new WindowPlacementSettings
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            IsMaximized = isMaximized
        };
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Restored window placement ({Left}, {Top}, {Width}x{Height}, Maximized={IsMaximized}).")]
    private static partial void LogWindowRestored(ILogger logger, double left, double top, double width, double height, bool isMaximized);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Saved window placement ({Left}, {Top}, {Width}x{Height}, Maximized={IsMaximized}).")]
    private static partial void LogWindowSaved(ILogger logger, double left, double top, double width, double height, bool isMaximized);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to persist window placement.")]
    private static partial void LogWindowSaveFailed(ILogger logger, Exception exception);
}
