using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PngFrameExporterTests
{
    [Theory]
    [InlineData(0xFF000000u, 0xFFFFFFFFu, 0xFF7F7F7Fu)]
    [InlineData(0xFF49003Cu, 0xFFFF9AFFu, 0xFFA44D9Du)]
    [InlineData(0xFF123456u, 0xFF123456u, 0xFF123456u)]
    [InlineData(0xFF000000u, 0xFF000000u, 0xFF000000u)]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu)]
    public void BlendFrames50_ComputesExactPerChannelAverage(uint previousPixel, uint currentPixel, uint expectedPixel)
    {
        uint[] previous = [previousPixel, 0xFF102030u];
        uint[] current = [currentPixel, 0xFF102030u];
        uint[] destination = new uint[2];

        PngFrameExporter.BlendFrames50(previous, current, destination);

        Assert.Equal(expectedPixel, destination[0]);
        Assert.Equal(0xFF102030u, destination[1]);
    }

    [Fact]
    public void ApplyPhosphorDecay_ZeroPercent_IsNoOp()
    {
        uint[] current = [0xFF102030u];
        uint[] afterglow = [0xFFFFFFFFu];

        PngFrameExporter.ApplyPhosphorDecay(current, afterglow, 0);

        Assert.Equal(0xFF102030u, current[0]);
        Assert.Equal(0xFFFFFFFFu, afterglow[0]);
    }

    [Fact]
    public void ApplyPhosphorDecay_DecaysPreviousAndTakesMaxPerChannel()
    {
        // decayPercent = 50 -> decay256 = 50 * 235 / 100 = 117
        // prev = (200, 100, 40): decayed = (91, 45, 18)
        // curr = (50, 80, 10)  -> max    = (91, 80, 18)
        uint[] current = [0x0032500Au];
        uint[] afterglow = [0xFFC86428u];

        PngFrameExporter.ApplyPhosphorDecay(current, afterglow, 50);

        uint expected = 0xFF000000u | (91u << 16) | (80u << 8) | 18u;
        Assert.Equal(expected, current[0]);
        Assert.Equal(expected, afterglow[0]);
    }

    [Fact]
    public void ApplyPhosphorDecay_ClampsPercentAbove100()
    {
        // clamped = 100 -> decay256 = 235; 255 * 235 >> 8 = 234
        uint[] current = [0xFF000000u];
        uint[] afterglow = [0xFFFFFFFFu];

        PngFrameExporter.ApplyPhosphorDecay(current, afterglow, 150);

        uint expected = 0xFFEAEAEAu;
        Assert.Equal(expected, current[0]);
        Assert.Equal(expected, afterglow[0]);
    }
}
