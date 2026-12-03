using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed class RasterDemoSceneTests
{
    private const uint Grey = 0xFF3A3F4Bu;
    private static readonly uint[] BarColours =
    [
        0xFFEBEBEBu, 0xFFEBEB10u, 0xFF10EBEBu, 0xFF10EB10u,
        0xFFEB10EBu, 0xFFEB1010u, 0xFF1010EBu, 0xFF181818u
    ];

    private static RasterDisplayConfig SmallConfig(int width = 16, int height = 8) => new()
    {
        Width = width,
        Height = height,
        PixelFormat = RasterPixelFormat.Bgra32
    };

    private static uint[] Snapshot(TripleBufferedRasterSurface surface)
    {
        uint[] pixels = new uint[surface.Config.Width * surface.Config.Height];
        Assert.True(surface.TryCopyCurrentFrameBgra32(pixels, out _));
        return pixels;
    }

    [Fact]
    public void ScrollingBars_MovesTwoPixelsPerFrameAndKeepsGreyBand()
    {
        TripleBufferedRasterSurface surface = new(SmallConfig());
        RasterTestPatternGenerator generator = new(surface) { Pattern = RasterTestPattern.ScrollingBars };

        generator.RenderSingleFrame(); // frame 1: offset 2
        uint[] pixels = Snapshot(surface);

        for (int y = 0; y < 7; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                int source = (x + 2) % 16;
                Assert.Equal(BarColours[source * 8 / 16], pixels[y * 16 + x]);
            }
        }

        for (int x = 0; x < 16; x++)
        {
            Assert.Equal(Grey, pixels[7 * 16 + x]);
        }

        generator.Dispose();
    }

    [Fact]
    public void DelayedScene_ShowsTheScrollingBarsOfTheFrameDelayFramesAgo()
    {
        TripleBufferedRasterSurface liveSurface = new(SmallConfig());
        RasterTestPatternGenerator live = new(liveSurface) { Pattern = RasterTestPattern.ScrollingBars };
        live.RenderSingleFrame(); // the live scene of frame 1
        uint[] frameOne = Snapshot(liveSurface);

        TripleBufferedRasterSurface delayedSurface = new(SmallConfig());
        RasterTestPatternGenerator delayed = new(delayedSurface)
        {
            Pattern = RasterTestPattern.DelayedScene,
            DelayFrames = 2
        };

        delayed.RenderSingleFrame(); // frame 1: nothing written two frames before, so black
        Assert.All(Snapshot(delayedSurface), p => Assert.Equal(0xFF000000u, p));
        delayed.RenderSingleFrame(); // frame 2: still black
        Assert.All(Snapshot(delayedSurface), p => Assert.Equal(0xFF000000u, p));
        delayed.RenderSingleFrame(); // frame 3: shows the live scene of frame 1

        Assert.Equal(frameOne, Snapshot(delayedSurface));

        live.Dispose();
        delayed.Dispose();
    }

    [Fact]
    public void FrameRateLimitAndDelayFrames_AreClampedToTheirRanges()
    {
        TripleBufferedRasterSurface surface = new(SmallConfig());
        RasterTestPatternGenerator generator = new(surface);

        generator.FrameRateLimit = 100_000;
        generator.DelayFrames = 0;

        Assert.Equal(IRasterDisplayController.MaxFrameRateLimit, generator.FrameRateLimit);
        Assert.Equal(1, generator.DelayFrames);
        Assert.Equal(RasterRefreshMode.Paced, generator.RefreshMode);
        generator.Dispose();
    }

    [Fact]
    public void PacedLoop_FollowsTheFrameRateLimit_UnlimitedDoesNot()
    {
        TripleBufferedRasterSurface paced = new(SmallConfig());
        using (RasterTestPatternGenerator generator = new(paced) { FrameRateLimit = 10 })
        {
            generator.Start();
            Thread.Sleep(500);
            generator.Stop();
        }

        // 10 frames a second for half a second is about 5 frames; the bound leaves room for a slow scheduler.
        Assert.InRange(paced.FrameVersion, 1, 12);

        TripleBufferedRasterSurface unlimited = new(SmallConfig());
        using (RasterTestPatternGenerator generator = new(unlimited) { RefreshMode = RasterRefreshMode.Unlimited, FrameRateLimit = 10 })
        {
            generator.Start();
            Thread.Sleep(200);
            generator.Stop();
        }

        Assert.True(unlimited.FrameVersion > 50, $"unlimited loop produced {unlimited.FrameVersion} frames");
    }

    [Fact]
    public void CrtEffect_ZeroStrengthLeavesPictureUnchanged()
    {
        uint[] pixels = [0xFF102030u, 0xFF405060u, 0xFF708090u, 0xFFA0B0C0u];
        uint[] before = (uint[])pixels.Clone();

        RasterCrtEffect.Apply(pixels, 2, 2, 0);

        Assert.Equal(before, pixels);
    }

    [Fact]
    public void CrtEffect_DarkensEverySecondRowAndKeepsTheOthers()
    {
        uint[] pixels = new uint[4 * 2];
        pixels.AsSpan().Fill(0xFFFFFFFFu);

        RasterCrtEffect.Apply(pixels, 4, 2, 100);

        Assert.All(pixels.AsSpan(0, 4).ToArray(), p => Assert.Equal(0xFFFFFFFFu, p));
        uint dimmed = pixels[4];
        int channel = (int)(dimmed & 0xFF);
        Assert.InRange(channel, 120, 135);
    }

    [Fact]
    public unsafe void SharpScaler_IntegerScaleIsPlainNearestNeighbour()
    {
        uint[] source = [0xFF000000u, 0xFFFFFFFFu];
        uint[] target = new uint[4 * 2];
        RasterSharpScaler scaler = new();

        fixed (uint* src = source)
        fixed (uint* dst = target)
        {
            scaler.Scale(src, 2, 1, dst, 4, 2, 4);
        }

        uint[] expected = [0xFF000000u, 0xFF000000u, 0xFFFFFFFFu, 0xFFFFFFFFu];
        Assert.Equal(expected, target.AsSpan(0, 4).ToArray());
        Assert.Equal(target.AsSpan(0, 4).ToArray(), target.AsSpan(4, 4).ToArray());
    }

    [Fact]
    public unsafe void SharpScaler_BlendsOnlyAtTheSeam()
    {
        uint[] source = [0xFF000000u, 0xFFFFFFFFu];
        uint[] target = new uint[3];
        RasterSharpScaler scaler = new();

        fixed (uint* src = source)
        fixed (uint* dst = target)
        {
            scaler.Scale(src, 2, 1, dst, 3, 1, 3);
        }

        Assert.Equal(0xFF000000u, target[0]);
        Assert.Equal(0xFFFFFFFFu, target[2]);
        int middle = (int)(target[1] & 0xFF);
        Assert.InRange(middle, 100, 160);
    }
}
