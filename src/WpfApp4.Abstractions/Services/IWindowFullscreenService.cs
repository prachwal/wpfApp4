namespace WpfApp4.Services;

/// <summary>
/// Coordinates application-wide true fullscreen mode across the shell window and active views.
/// </summary>
public interface IWindowFullscreenService
{
    bool IsFullScreen { get; }

    event EventHandler<bool>? FullScreenChanged;

    void SetFullScreen(bool fullScreen);

    void ToggleFullScreen();
}
