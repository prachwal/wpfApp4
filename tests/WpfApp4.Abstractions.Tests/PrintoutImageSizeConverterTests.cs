using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfApp4.Converters;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PrintoutImageSizeConverterTests
{
    private static readonly PrintoutImageSizeConverter Converter = new();

    private static BitmapSource Image(int width, int height) =>
        BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width);

    private static object Width(object? image, PrintoutZoomMode mode, double zoom, double viewportWidth, double viewportHeight) =>
        Converter.Convert([image!, mode, zoom, viewportWidth, viewportHeight], typeof(double), null!, CultureInfo.InvariantCulture);

    [Fact]
    public void FitPage_ScalesThePageSoThatItFitsTheViewportInBothDirections()
    {
        // 1000 x 2000 in a viewport of 524 x 524 (the converter keeps 24 free): the height limits the scale to 0.25
        Assert.Equal(250.0, Width(Image(1000, 2000), PrintoutZoomMode.FitPage, 1, 524, 524));
        // a wide page is limited by the width
        Assert.Equal(500.0, Width(Image(2000, 1000), PrintoutZoomMode.FitPage, 1, 524, 524));
    }

    [Fact]
    public void FitWidth_UsesTheViewportWidth()
    {
        Assert.Equal(500.0, Width(Image(1000, 2000), PrintoutZoomMode.FitWidth, 1, 524, 100));
    }

    [Fact]
    public void Custom_IsThePixelWidthTimesTheZoom()
    {
        Assert.Equal(1500.0, Width(Image(1000, 2000), PrintoutZoomMode.Custom, 1.5, 10, 10));
        Assert.Equal(250.0, Width(Image(1000, 2000), PrintoutZoomMode.Custom, 0.25, 10, 10));
    }

    [Fact]
    public void ATinyOrUnknownViewportDoesNotGiveANegativeOrNanSize()
    {
        Assert.Equal(1.0, Width(Image(1000, 2000), PrintoutZoomMode.FitPage, 1, 10, 10)); // less than the margin: one pixel at least
        Assert.Equal(1.0, Width(Image(1000, 2000), PrintoutZoomMode.FitWidth, 1, double.NaN, double.NaN));
    }

    [Fact]
    public void WithoutAnImageThereIsNothingToSize()
    {
        Assert.Same(DependencyProperty.UnsetValue, Width(null, PrintoutZoomMode.FitPage, 1, 500, 500));
        Assert.Same(DependencyProperty.UnsetValue,
            Converter.Convert([DependencyProperty.UnsetValue], typeof(double), null!, CultureInfo.InvariantCulture));
    }
}
