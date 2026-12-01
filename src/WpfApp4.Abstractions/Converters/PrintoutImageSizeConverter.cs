using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using WpfApp4.ViewModels;

namespace WpfApp4.Converters;

/// <summary>
/// The width of the page image in the preview, from the page, the zoom mode and factor and the size of the scroll area:
/// <c>[image, mode, zoom, viewportWidth, viewportHeight]</c>. The height follows from the aspect ratio. The fit modes leave
/// room for a margin and a scroll bar, so that the scroll bar appearing does not change the size again.
/// </summary>
public sealed class PrintoutImageSizeConverter : IMultiValueConverter
{
    private const double Margin = 24;

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [BitmapSource image, PrintoutZoomMode mode, double zoom, double viewportWidth, double viewportHeight]
            || image.PixelWidth <= 0 || image.PixelHeight <= 0)
        {
            return DependencyProperty.UnsetValue;
        }

        double width = image.PixelWidth, height = image.PixelHeight;
        double availableWidth = Available(viewportWidth), availableHeight = Available(viewportHeight);
        double scale = mode switch
        {
            PrintoutZoomMode.FitPage => Math.Min(availableWidth / width, availableHeight / height),
            PrintoutZoomMode.FitWidth => availableWidth / width,
            _ => zoom,
        };
        return Math.Max(1.0, width * scale);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static double Available(double viewport) =>
        double.IsFinite(viewport) ? Math.Max(1.0, viewport - Margin) : 1.0;
}
