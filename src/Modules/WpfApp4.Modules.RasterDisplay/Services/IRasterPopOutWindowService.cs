using WpfApp4.ViewModels;

namespace WpfApp4.Modules.RasterDisplay.Services;

/// <summary>
/// Manages the optional detached pop-out emulator display window.
/// </summary>
public interface IRasterPopOutWindowService
{
    bool IsOpen { get; }

    event EventHandler? WindowClosed;

    void OpenOrActivate(RasterDisplayViewModel viewModel);

    void Close();
}
