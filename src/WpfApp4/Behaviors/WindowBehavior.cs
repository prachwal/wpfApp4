using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using WpfApp4.Services;

namespace WpfApp4.Behaviors;

public static class WindowBehavior
{
    public static readonly DependencyProperty WindowStateServiceProperty =
        DependencyProperty.RegisterAttached(
            "WindowStateService",
            typeof(IWindowStateService),
            typeof(WindowBehavior),
            new PropertyMetadata(null, OnWindowStateServiceChanged));

    public static readonly DependencyProperty ClosingCommandProperty =
        DependencyProperty.RegisterAttached(
            "ClosingCommand",
            typeof(ICommand),
            typeof(WindowBehavior),
            new PropertyMetadata(null, OnClosingCommandChanged));

    public static readonly DependencyProperty DialogResultProperty =
        DependencyProperty.RegisterAttached(
            "DialogResult",
            typeof(DialogResult?),
            typeof(WindowBehavior),
            new PropertyMetadata(null, OnDialogResultChanged));

    public static readonly DependencyProperty MinimizeToTrayProperty =
        DependencyProperty.RegisterAttached(
            "MinimizeToTray",
            typeof(bool),
            typeof(WindowBehavior),
            new PropertyMetadata(false, OnMinimizeToTrayChanged));

    public static readonly DependencyProperty TrayIconServiceProperty =
        DependencyProperty.RegisterAttached(
            "TrayIconService",
            typeof(ITrayIconService),
            typeof(WindowBehavior),
            new PropertyMetadata(null, OnTrayIconServiceChanged));

    public static readonly DependencyProperty IsFullScreenProperty =
        DependencyProperty.RegisterAttached(
            "IsFullScreen",
            typeof(bool),
            typeof(WindowBehavior),
            new PropertyMetadata(false, OnIsFullScreenChanged));

    private static readonly DependencyProperty FullscreenRestoreStateProperty =
        DependencyProperty.RegisterAttached(
            "FullscreenRestoreState",
            typeof(FullscreenRestoreState),
            typeof(WindowBehavior),
            new PropertyMetadata(null));

    private static readonly DependencyProperty IsClosingHookedProperty =
        DependencyProperty.RegisterAttached(
            "IsClosingHooked",
            typeof(bool),
            typeof(WindowBehavior),
            new PropertyMetadata(false));

    private static readonly DependencyProperty IsStateChangedHookedProperty =
        DependencyProperty.RegisterAttached(
            "IsStateChangedHooked",
            typeof(bool),
            typeof(WindowBehavior),
            new PropertyMetadata(false));

    private static readonly DependencyProperty TraySubscriptionProperty =
        DependencyProperty.RegisterAttached(
            "TraySubscription",
            typeof(TrayWindowSubscription),
            typeof(WindowBehavior),
            new PropertyMetadata(null));

    public static IWindowStateService? GetWindowStateService(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (IWindowStateService?)obj.GetValue(WindowStateServiceProperty);
    }

    public static void SetWindowStateService(DependencyObject obj, IWindowStateService? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(WindowStateServiceProperty, value);
    }

    public static ICommand? GetClosingCommand(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (ICommand?)obj.GetValue(ClosingCommandProperty);
    }

    public static void SetClosingCommand(DependencyObject obj, ICommand? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(ClosingCommandProperty, value);
    }

    public static DialogResult? GetDialogResult(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (DialogResult?)obj.GetValue(DialogResultProperty);
    }

    public static void SetDialogResult(DependencyObject obj, DialogResult? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(DialogResultProperty, value);
    }

    public static bool GetMinimizeToTray(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (bool)obj.GetValue(MinimizeToTrayProperty);
    }

    public static void SetMinimizeToTray(DependencyObject obj, bool value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(MinimizeToTrayProperty, value);
    }

    public static ITrayIconService? GetTrayIconService(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (ITrayIconService?)obj.GetValue(TrayIconServiceProperty);
    }

    public static void SetTrayIconService(DependencyObject obj, ITrayIconService? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(TrayIconServiceProperty, value);
    }

    public static bool GetIsFullScreen(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (bool)obj.GetValue(IsFullScreenProperty);
    }

    public static void SetIsFullScreen(DependencyObject obj, bool value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(IsFullScreenProperty, value);
    }

    private static void OnWindowStateServiceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || e.NewValue is not IWindowStateService service)
        {
            return;
        }

        EnsureClosingHooked(window);

        if (window.IsLoaded)
        {
            service.Restore(window);
        }
        else
        {
            void OnSourceInitialized(object? sender, EventArgs args)
            {
                window.SourceInitialized -= OnSourceInitialized;
                GetWindowStateService(window)?.Restore(window);
            }

            window.SourceInitialized += OnSourceInitialized;
        }
    }

    private static void OnClosingCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window && e.NewValue is ICommand)
        {
            EnsureClosingHooked(window);
        }
    }

    private static void OnMinimizeToTrayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window)
        {
            EnsureStateChangedHooked(window);
        }
    }

    private static void OnTrayIconServiceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window)
        {
            return;
        }

        EnsureStateChangedHooked(window);

        if (window.GetValue(TraySubscriptionProperty) is TrayWindowSubscription existing)
        {
            existing.Detach();
            window.ClearValue(TraySubscriptionProperty);
        }

        if (e.NewValue is ITrayIconService newService)
        {
            TrayWindowSubscription subscription = new(window, newService);
            window.SetValue(TraySubscriptionProperty, subscription);
        }
    }

    private static void OnIsFullScreenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || e.NewValue is not bool fullScreen)
        {
            return;
        }

        if (e.OldValue is bool oldValue && oldValue == fullScreen)
        {
            return;
        }

        if (fullScreen)
        {
            EnsureClosingHooked(window);
            window.SetValue(
                FullscreenRestoreStateProperty,
                new FullscreenRestoreState(window.WindowStyle, window.ResizeMode, window.WindowState));

            // Maximized -> borderless maximized requires dropping to Normal first so WPF covers the taskbar.
            if (window.WindowState == WindowState.Maximized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.ResizeMode = ResizeMode.NoResize;
            window.WindowStyle = WindowStyle.None;
            window.WindowState = WindowState.Maximized;
        }
        else
        {
            RestoreFromFullScreen(window);
        }
    }

    private static void RestoreFromFullScreen(Window window)
    {
        FullscreenRestoreState? saved = window.GetValue(FullscreenRestoreStateProperty) as FullscreenRestoreState;
        window.ClearValue(FullscreenRestoreStateProperty);
        window.WindowStyle = saved?.WindowStyle ?? WindowStyle.SingleBorderWindow;
        window.ResizeMode = saved?.ResizeMode ?? ResizeMode.CanResize;
        window.WindowState = saved?.WindowState ?? WindowState.Normal;
    }

    private static void OnDialogResultChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || e.NewValue is not DialogResult result)
        {
            return;
        }

        try
        {
            window.DialogResult = result is DialogResult.Ok or DialogResult.Yes;
        }
        catch (InvalidOperationException)
        {
            window.Close();
        }
    }

    private static void EnsureClosingHooked(Window window)
    {
        if ((bool)window.GetValue(IsClosingHookedProperty))
        {
            return;
        }

        window.SetValue(IsClosingHookedProperty, true);
        window.Closing += OnWindowClosing;
    }

    private static void EnsureStateChangedHooked(Window window)
    {
        if ((bool)window.GetValue(IsStateChangedHookedProperty))
        {
            return;
        }

        window.SetValue(IsStateChangedHookedProperty, true);
        window.StateChanged += OnWindowStateChanged;
    }

    private static void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized && GetMinimizeToTray(window))
        {
            window.Hide();
            GetTrayIconService(window)?.Show();
        }
    }

    private static void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        ICommand? closingCommand = GetClosingCommand(window);
        if (closingCommand is not null && closingCommand.CanExecute(e))
        {
            closingCommand.Execute(e);
        }

        if (e.Cancel)
        {
            return;
        }

        if (GetIsFullScreen(window))
        {
            RestoreFromFullScreen(window);
        }

        IWindowStateService? stateService = GetWindowStateService(window);
        if (stateService is not null)
        {
            stateService.SaveAsync(window).GetAwaiter().GetResult();
        }
    }

    private sealed record FullscreenRestoreState(WindowStyle WindowStyle, ResizeMode ResizeMode, WindowState WindowState);

    private sealed class TrayWindowSubscription
    {
        private readonly Window _window;
        private readonly ITrayIconService _trayIconService;

        public TrayWindowSubscription(Window window, ITrayIconService trayIconService)
        {
            _window = window;
            _trayIconService = trayIconService;
            _trayIconService.ShowRequested += OnShowRequested;
            _trayIconService.ExitRequested += OnExitRequested;
            _window.Closed += OnWindowClosed;
        }

        public void Detach()
        {
            _trayIconService.ShowRequested -= OnShowRequested;
            _trayIconService.ExitRequested -= OnExitRequested;
            _window.Closed -= OnWindowClosed;
        }

        private void OnShowRequested(object? sender, EventArgs e)
        {
            _window.Dispatcher.InvokeAsync(() =>
            {
                _window.Show();
                if (_window.WindowState == WindowState.Minimized)
                {
                    _window.WindowState = WindowState.Normal;
                }

                _window.Activate();
                _trayIconService.Hide();
            });
        }

        private void OnExitRequested(object? sender, EventArgs e)
        {
            _window.Dispatcher.InvokeAsync(() =>
            {
                _window.Close();
            });
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _trayIconService.Hide();
            Detach();
        }
    }
}
