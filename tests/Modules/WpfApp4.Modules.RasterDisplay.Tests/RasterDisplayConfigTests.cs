using WpfApp4.RasterDisplay;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed class RasterDisplayConfigTests
{
    [Fact]
    public void VgaMode13h_ComputesExactFourThirdsDisplayAspectRatio()
    {
        RasterDisplayConfig config = RasterDisplayPresets.VgaMode13h.Config;
        config.Validate();

        Assert.Equal(320, config.VisibleWidth);
        Assert.Equal(200, config.VisibleHeight);
        Assert.Equal(5.0 / 6.0, config.PixelAspectRatio, precision: 6);
        Assert.Equal(4.0 / 3.0, config.DisplayAspectRatio, precision: 6);
    }

    [Fact]
    public void QuarterTurnRotation_SwapsOutputDimensionsAndPixelAspect()
    {
        RasterDisplayConfig config = new()
        {
            Width = 320,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 6.0,
            Rotation = RasterRotation.Rotate90
        };

        config.Validate();

        Assert.True(config.IsQuarterTurn);
        Assert.Equal(200, config.OutputWidth);
        Assert.Equal(320, config.OutputHeight);
        // Rotated 90°: (200 * 6) / (320 * 5) = 1200 / 1600 = 0.75 (3:4 portrait)
        Assert.Equal(0.75, config.DisplayAspectRatio, precision: 6);
    }

    [Fact]
    public void OverscanCrop_ReducesVisibleAndOutputDimensions()
    {
        RasterDisplayConfig config = new()
        {
            Width = 256,
            Height = 240,
            PixelAspectX = 8.0,
            PixelAspectY = 7.0,
            CropLeft = 8,
            CropRight = 8,
            CropTop = 8,
            CropBottom = 8
        };

        config.Validate();

        Assert.Equal(240, config.VisibleWidth);
        Assert.Equal(224, config.VisibleHeight);
        Assert.Equal(240, config.OutputWidth);
        Assert.Equal(224, config.OutputHeight);
    }

    [Theory]
    [InlineData(0, 200, 1.0, 1.0, 0, 0, 0, 0)]
    [InlineData(320, 0, 1.0, 1.0, 0, 0, 0, 0)]
    [InlineData(9000, 200, 1.0, 1.0, 0, 0, 0, 0)]
    [InlineData(320, 200, 0.0, 1.0, 0, 0, 0, 0)]
    [InlineData(320, 200, 1.0, -1.0, 0, 0, 0, 0)]
    [InlineData(320, 200, double.NaN, 1.0, 0, 0, 0, 0)]
    [InlineData(320, 200, 1.0, 1.0, -1, 0, 0, 0)]
    [InlineData(320, 200, 1.0, 1.0, 160, 0, 160, 0)]
    [InlineData(320, 200, 1.0, 1.0, 0, 100, 0, 100)]
    public void Validate_RejectsInvalidGeometry(
        int width,
        int height,
        double parX,
        double parY,
        int cropL,
        int cropT,
        int cropR,
        int cropB)
    {
        RasterDisplayConfig config = new()
        {
            Width = width,
            Height = height,
            PixelAspectX = parX,
            PixelAspectY = parY,
            CropLeft = cropL,
            CropTop = cropT,
            CropRight = cropR,
            CropBottom = cropB
        };

        Assert.Throws<ArgumentOutOfRangeException>(config.Validate);
    }

    [Fact]
    public void Presets_AllValidateCleanly()
    {
        Assert.NotEmpty(RasterDisplayPresets.All);
        foreach (RasterDisplayPreset preset in RasterDisplayPresets.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Id));
            Assert.False(string.IsNullOrWhiteSpace(preset.Name));
            preset.Config.Validate();
        }
    }
}
