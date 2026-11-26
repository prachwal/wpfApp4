using System.Windows;
using WpfApp4.Configuration;

namespace WpfApp4.Services;

public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;
}

public interface IWindowStateService
{
    void Restore(Window window);

    Task SaveAsync(Window window, CancellationToken cancellationToken = default);

    WindowPlacementSettings ClampToScreen(WindowPlacementSettings placement, ScreenRect virtualScreen);
}
