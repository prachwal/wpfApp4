using System.Windows;
using WpfApp4.Configuration;
using WpfApp4.Controls;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PixelPerfectViewportTests
{
    [Fact]
    public void ComputeLayout_IntegerMode_640x400In1920x1080At100Dpi_Scales2xCenteredNearestNeighbor()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 1920,
            containerDipH: 1080,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            pixelW: 640,
            pixelH: 400,
            sourceDipW: 640,
            sourceDipH: 480,
            MonitorScalingMode.Integer);

        Assert.Equal(2, layout.IntegerFactor);
        Assert.True(layout.UseNearestNeighbor);
        Assert.Equal(new Rect(320, 140, 1280, 800), layout.ChildRect);
    }

    [Fact]
    public void ComputeLayout_IntegerMode_640x480At125Dpi_MatchesPhysicalInteger2x()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 1536,
            containerDipH: 864,
            dpiScaleX: 1.25,
            dpiScaleY: 1.25,
            pixelW: 640,
            pixelH: 480,
            sourceDipW: 640,
            sourceDipH: 480,
            MonitorScalingMode.Integer);

        Assert.Equal(2, layout.IntegerFactor);
        Assert.True(layout.UseNearestNeighbor);
        Assert.Equal(1024, layout.ChildRect.Width, 6);
        Assert.Equal(768, layout.ChildRect.Height, 6);
        Assert.Equal(256, layout.ChildRect.X, 6);
        Assert.Equal(48, layout.ChildRect.Y, 6);
    }

    [Fact]
    public void ComputeLayout_IntegerMode_SmallerThan1x_FallsBackToFit4By3Smooth()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 500,
            containerDipH: 400,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            pixelW: 640,
            pixelH: 400,
            sourceDipW: 640,
            sourceDipH: 480,
            MonitorScalingMode.Integer);

        Assert.Equal(0, layout.IntegerFactor);
        Assert.False(layout.UseNearestNeighbor);
        Assert.Equal(500, layout.ChildRect.Width, 6);
        Assert.Equal(375, layout.ChildRect.Height, 6);
        Assert.Equal(4.0 / 3.0, layout.ChildRect.Width / layout.ChildRect.Height, 4);
    }

    [Fact]
    public void ComputeLayout_IntegerMode_NonSquare2To1Source_DoublesVerticalStep()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 1920,
            containerDipH: 1080,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            pixelW: 768,
            pixelH: 272,
            sourceDipW: 768,
            sourceDipH: 576,
            MonitorScalingMode.Integer);

        Assert.Equal(1, layout.IntegerFactor);
        Assert.True(layout.UseNearestNeighbor);
        Assert.Equal(768, layout.ChildRect.Width, 6);
        Assert.Equal(544, layout.ChildRect.Height, 6);
    }

    [Fact]
    public void ComputeLayout_FitMode_640x400With4By3DipsIn1920x1080_FillsHeightCentered()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 1920,
            containerDipH: 1080,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            pixelW: 640,
            pixelH: 400,
            sourceDipW: 640,
            sourceDipH: 480,
            MonitorScalingMode.Fit);

        Assert.Equal(0, layout.IntegerFactor);
        Assert.False(layout.UseNearestNeighbor);
        Assert.Equal(new Rect(240, 0, 1440, 1080), layout.ChildRect);
    }

    [Fact]
    public void ComputeLayout_FitMode_640x400With4By3DipsIn1100x820WindowedGui_FillsHeightCentered()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 1100,
            containerDipH: 820,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            pixelW: 640,
            pixelH: 400,
            sourceDipW: 640,
            sourceDipH: 480,
            MonitorScalingMode.Fit);

        Assert.Equal(0, layout.IntegerFactor);
        Assert.False(layout.UseNearestNeighbor);
        Assert.Equal(new Rect(3, 0, 1093, 820), layout.ChildRect);
    }

    [Fact]
    public void Defaults_ScalingMode_IsFit()
    {
        object defaultMetadataValue = PixelPerfectViewport.ScalingModeProperty.GetMetadata(typeof(PixelPerfectViewport)).DefaultValue;
        MachineDisplaySetting displaySetting = new(
            ShowScanlines: false,
            EnableFrameBlending: false,
            PhosphorMode: MonitorPhosphorMode.Color,
            CrtStrength: 0,
            ColorBleed: 0,
            Saturation: 100);

        Assert.Equal(MonitorScalingMode.Fit, defaultMetadataValue);
        Assert.Equal(MonitorScalingMode.Fit, displaySetting.ScalingMode);
        Assert.Equal(0, PixelPerfectViewport.CrtCurvatureProperty.GetMetadata(typeof(PixelPerfectViewport)).DefaultValue);
        Assert.Equal(0, PixelPerfectViewport.CrtGlowProperty.GetMetadata(typeof(PixelPerfectViewport)).DefaultValue);
        Assert.Equal(0, displaySetting.PhosphorDecay);
        Assert.Equal(0, displaySetting.CrtCurvature);
        Assert.Equal(0, displaySetting.CrtGlow);
    }

    [Fact]
    public void ComputeLayout_InvalidDimensions_ReturnsDefault()
    {
        PixelPerfectLayout layout = PixelPerfectViewport.ComputeLayout(
            containerDipW: 0,
            containerDipH: 1080,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            pixelW: 640,
            pixelH: 400,
            sourceDipW: 640,
            sourceDipH: 480,
            MonitorScalingMode.Integer);

        Assert.Equal(default, layout);
    }
}
