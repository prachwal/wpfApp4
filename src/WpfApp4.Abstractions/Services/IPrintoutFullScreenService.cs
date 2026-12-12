using WpfApp4.ViewModels;

namespace WpfApp4.Services;

/// <summary>Opens the full screen printout preview window.</summary>
public interface IPrintoutFullScreenService
{
    void Open(PrintoutPreviewViewModel preview);
}
