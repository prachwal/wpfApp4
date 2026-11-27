using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed class RasterGeometryCalculatorTests
{
    [Fact]
    public void ComputeViewport_FitMode_PillarboxesVgaFourThirdsInsideWideContainer()
    {
        RasterDisplayConfig config = RasterDisplayPresets.VgaMode13h.Config with
        {
            ScalingMode = RasterScalingMode.Fit
        };

        RasterViewportRect rect = RasterGeometryCalculator.ComputeViewport(1920.0, 1080.0, config);

        // 4:3 inside 1920x1080 -> 1440x1080 centered at X = 240
        Assert.Equal(240.0, rect.X, precision: 4);
        Assert.Equal(0.0, rect.Y, precision: 4);
        Assert.Equal(1440.0, rect.Width, precision: 4);
        Assert.Equal(1080.0, rect.Height, precision: 4);
    }

    [Fact]
    public void ComputeViewport_FitMode_LetterboxesWideImageInsideTallContainer()
    {
        RasterDisplayConfig config = new()
        {
            Width = 640,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 12.0,
            ScalingMode = RasterScalingMode.Fit
        };

        // DAR = (640*5)/(200*12) = 4/3; inside 800x1000 -> 800x600 centered at Y = 200
        RasterViewportRect rect = RasterGeometryCalculator.ComputeViewport(800.0, 1000.0, config);

        Assert.Equal(0.0, rect.X, precision: 4);
        Assert.Equal(200.0, rect.Y, precision: 4);
        Assert.Equal(800.0, rect.Width, precision: 4);
        Assert.Equal(600.0, rect.Height, precision: 4);
    }

    [Fact]
    public void ComputeViewport_IntegerScale_UsesLargestWholeMultiple()
    {
        RasterDisplayConfig config = new()
        {
            Width = 160,
            Height = 144,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            ScalingMode = RasterScalingMode.IntegerScale
        };

        // 160x144 inside 700x650 -> max integer factor is 4 (640x576)
        RasterViewportRect rect = RasterGeometryCalculator.ComputeViewport(700.0, 650.0, config);

        Assert.Equal(640.0, rect.Width, precision: 4);
        Assert.Equal(576.0, rect.Height, precision: 4);
        Assert.Equal(30.0, rect.X, precision: 4);
        Assert.Equal(37.0, rect.Y, precision: 4);
        Assert.Equal(4.0, rect.ScaleX, precision: 4);
        Assert.Equal(4.0, rect.ScaleY, precision: 4);
    }

    [Fact]
    public void ComputeViewport_IntegerScale_FallsBackToFitWhenContainerSmallerThan1x()
    {
        RasterDisplayConfig config = new()
        {
            Width = 320,
            Height = 240,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            ScalingMode = RasterScalingMode.IntegerScale
        };

        RasterViewportRect rect = RasterGeometryCalculator.ComputeViewport(160.0, 160.0, config);

        Assert.Equal(160.0, rect.Width, precision: 4);
        Assert.Equal(120.0, rect.Height, precision: 4);
        Assert.Equal(0.0, rect.X, precision: 4);
        Assert.Equal(20.0, rect.Y, precision: 4);
    }

    [Fact]
    public void ComputeViewport_StretchMode_FillsEntireContainer()
    {
        RasterDisplayConfig config = RasterDisplayPresets.NesNtsc.Config with
        {
            ScalingMode = RasterScalingMode.Stretch
        };

        RasterViewportRect rect = RasterGeometryCalculator.ComputeViewport(1000.0, 500.0, config);

        Assert.Equal(0.0, rect.X, precision: 4);
        Assert.Equal(0.0, rect.Y, precision: 4);
        Assert.Equal(1000.0, rect.Width, precision: 4);
        Assert.Equal(500.0, rect.Height, precision: 4);
    }

    [Fact]
    public void ComputeViewport_DegenerateContainer_ReturnsEmptyRect()
    {
        RasterDisplayConfig config = RasterDisplayPresets.VgaMode13h.Config;

        Assert.Equal(default, RasterGeometryCalculator.ComputeViewport(0.0, 100.0, config));
        Assert.Equal(default, RasterGeometryCalculator.ComputeViewport(100.0, -5.0, config));
        Assert.Equal(default, RasterGeometryCalculator.ComputeViewport(double.NaN, 100.0, config));
    }
}
