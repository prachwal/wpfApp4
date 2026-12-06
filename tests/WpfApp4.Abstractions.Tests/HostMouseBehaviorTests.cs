using System.Windows;
using System.Windows.Media;
using WpfApp4.Behaviors;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class HostMouseBehaviorTests
{
    [Fact]
    public void TryMapHostToPicture_FourThreeDpiBitmapInUniformViewport_MapsCenterWithoutDistortion()
    {
        bool ok = HostMouseBehavior.TryMapHostToPicture(
            actualWidth: 800,
            actualHeight: 600,
            sourceDipWidth: 640,
            sourceDipHeight: 480,
            pixelWidth: 640,
            pixelHeight: 400,
            stretch: Stretch.Uniform,
            host: new Point(400, 300),
            out Point picture,
            out double scaleX,
            out double scaleY,
            out bool insidePicture);

        Assert.True(ok);
        Assert.True(insidePicture);
        Assert.Equal(800.0 / 640.0, scaleX, precision: 6);
        Assert.Equal(600.0 / 400.0, scaleY, precision: 6);
        Assert.Equal(320.0, picture.X, precision: 6);
        Assert.Equal(200.0, picture.Y, precision: 6);
    }

    [Fact]
    public void TryMapHostToPicture_StretchFillInIntegerViewport_ScalesDirectly()
    {
        bool ok = HostMouseBehavior.TryMapHostToPicture(
            actualWidth: 1280,
            actualHeight: 800,
            sourceDipWidth: 640,
            sourceDipHeight: 480,
            pixelWidth: 640,
            pixelHeight: 400,
            stretch: Stretch.Fill,
            host: new Point(640, 400),
            out Point picture,
            out double scaleX,
            out double scaleY,
            out bool insidePicture);

        Assert.True(ok);
        Assert.True(insidePicture);
        Assert.Equal(2.0, scaleX, precision: 6);
        Assert.Equal(2.0, scaleY, precision: 6);
        Assert.Equal(320.0, picture.X, precision: 6);
        Assert.Equal(200.0, picture.Y, precision: 6);
    }

    [Theory]
    [InlineData(640, 600, 320, 30, false)]
    [InlineData(640, 600, 320, 570, false)]
    [InlineData(640, 600, 320, 300, true)]
    [InlineData(1000, 600, 50, 300, false)]
    [InlineData(1000, 600, 950, 300, false)]
    [InlineData(1000, 600, 500, 300, true)]
    public void TryMapHostToPicture_LetterboxAndPillarboxMargins_ReportInsidePictureCorrectly(
        double actualWidth,
        double actualHeight,
        double hostX,
        double hostY,
        bool expectedInside)
    {
        bool ok = HostMouseBehavior.TryMapHostToPicture(
            actualWidth: actualWidth,
            actualHeight: actualHeight,
            sourceDipWidth: 640,
            sourceDipHeight: 480,
            pixelWidth: 640,
            pixelHeight: 400,
            stretch: Stretch.Uniform,
            host: new Point(hostX, hostY),
            out _,
            out _,
            out _,
            out bool insidePicture);

        Assert.True(ok);
        Assert.Equal(expectedInside, insidePicture);
    }

    [Fact]
    public void TryMapHostToPicture_StretchNone_CentersDipSize()
    {
        bool ok = HostMouseBehavior.TryMapHostToPicture(
            actualWidth: 840,
            actualHeight: 680,
            sourceDipWidth: 640,
            sourceDipHeight: 480,
            pixelWidth: 640,
            pixelHeight: 400,
            stretch: Stretch.None,
            host: new Point(420, 340),
            out Point picture,
            out double scaleX,
            out double scaleY,
            out bool insidePicture);

        Assert.True(ok);
        Assert.True(insidePicture);
        Assert.Equal(1.0, scaleX, precision: 6);
        Assert.Equal(1.2, scaleY, precision: 6);
        Assert.Equal(320.0, picture.X, precision: 6);
        Assert.Equal(200.0, picture.Y, precision: 6);
    }

    [Theory]
    [InlineData(0, 600, 640, 480, 640, 400)]
    [InlineData(800, 0, 640, 480, 640, 400)]
    [InlineData(800, 600, 0, 480, 640, 400)]
    [InlineData(800, 600, 640, 0, 640, 400)]
    [InlineData(800, 600, 640, 480, 0, 400)]
    [InlineData(800, 600, 640, 480, 640, 0)]
    public void TryMapHostToPicture_NonPositiveDimensions_ReturnsFalse(
        double actualWidth,
        double actualHeight,
        double sourceDipWidth,
        double sourceDipHeight,
        int pixelWidth,
        int pixelHeight)
    {
        bool ok = HostMouseBehavior.TryMapHostToPicture(
            actualWidth,
            actualHeight,
            sourceDipWidth,
            sourceDipHeight,
            pixelWidth,
            pixelHeight,
            Stretch.Uniform,
            new Point(10, 10),
            out _,
            out _,
            out _,
            out bool insidePicture);

        Assert.False(ok);
        Assert.False(insidePicture);
    }

    [Theory]
    [InlineData(0.0, 0.0, 640, 400, 0, 0)]
    [InlineData(640.0, 400.0, 640, 400, 65535, 65535)]
    [InlineData(320.0, 200.0, 640, 400, 32768, 32768)]
    [InlineData(-10.0, 500.0, 640, 400, 0, 65535)]
    [InlineData(100.0, 100.0, 0, 400, 0, 0)]
    [InlineData(100.0, 100.0, 640, 0, 0, 0)]
    public void MapPictureToAbsolute_NormalizesAndClampsCoordinates(
        double pictureX,
        double pictureY,
        int pixelWidth,
        int pixelHeight,
        ushort expectedX,
        ushort expectedY)
    {
        var (x, y) = HostMouseBehavior.MapPictureToAbsolute(new Point(pictureX, pictureY), pixelWidth, pixelHeight);

        Assert.Equal(expectedX, x);
        Assert.Equal(expectedY, y);
    }
}
