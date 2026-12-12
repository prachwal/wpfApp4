using WpfApp4.ViewModels;
using WpfApp4.Views;

namespace WpfApp4.Services;

/// <summary>Opens the full screen printout preview window through the application's view.</summary>
public sealed class PrintoutFullScreenService : IPrintoutFullScreenService
{
    public void Open(PrintoutPreviewViewModel preview) => PrintoutFullScreen.Open(preview);
}
