using System.Windows;
using WpfApp4.ViewModels;
using WpfApp4.Views;

namespace WpfApp4.Modules.RasterDisplay.Services;

internal sealed class RasterPopOutWindowService : IRasterPopOutWindowService
{
    private RasterDisplayWindow? _window;

    public bool IsOpen => _window is not null;

    public event EventHandler? WindowClosed;

    public void OpenOrActivate(RasterDisplayViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        if (_window is not null)
        {
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }

            _window.Activate();
            return;
        }

        RasterDisplayWindow window = new()
        {
            DataContext = viewModel,
            Owner = Application.Current?.MainWindow
        };

        window.Closed += OnWindowClosed;
        _window = window;
        window.Show();
    }

    public void Close()
    {
        if (_window is null)
        {
            return;
        }

        RasterDisplayWindow window = _window;
        _window = null;
        window.Closed -= OnWindowClosed;
        window.Close();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_window is not null)
        {
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        WindowClosed?.Invoke(this, EventArgs.Empty);
    }
}
