using System.Windows;
using WpfApp4.ViewModels;

namespace WpfApp4.Views;

/// <summary>Opens the printout of a machine in a window that fills the screen; Esc or F11 closes it.</summary>
public static class PrintoutFullScreen
{
    public static void Open(PrintoutPreviewViewModel preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        PrintoutFullScreenWindow window = new() { DataContext = preview, Owner = Application.Current?.MainWindow };
        preview.IsFullScreen = true;
        preview.FullScreenCloser = window.Close;
        window.Closed += (_, _) =>
        {
            preview.IsFullScreen = false;
            preview.FullScreenCloser = null;
        };
        window.Show();
        preview.Refresh(); // the tab behind may not be the selected one
    }
}
