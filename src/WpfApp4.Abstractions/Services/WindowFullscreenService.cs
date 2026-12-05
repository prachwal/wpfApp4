namespace WpfApp4.Services;

/// <summary>
/// Default <see cref="IWindowFullscreenService"/> tracking whether the main window is in true fullscreen mode.
/// </summary>
public sealed class WindowFullscreenService : IWindowFullscreenService
{
    public static IWindowFullscreenService Current { get; set; } = new WindowFullscreenService();

    public bool IsFullScreen { get; private set; }

    public event EventHandler<bool>? FullScreenChanged;

    public void SetFullScreen(bool fullScreen)
    {
        if (IsFullScreen == fullScreen)
        {
            return;
        }

        IsFullScreen = fullScreen;
        FullScreenChanged?.Invoke(this, fullScreen);
    }

    public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
}
