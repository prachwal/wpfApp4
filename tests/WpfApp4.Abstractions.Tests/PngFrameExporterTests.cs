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
}
