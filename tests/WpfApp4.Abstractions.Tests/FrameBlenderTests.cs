using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class FrameBlenderTests
{
    [Fact]
    public void Empty_HasNoFrameAndZeroPixels()
    {
        FrameBlender blender = new();

        Assert.False(blender.HasFrame);
        Assert.Equal(0, blender.PixelCount);
    }

    [Fact]
    public void SingleFrame_ComposeReturnsItUnblended()
    {
        FrameBlender blender = new();
        uint[] a = [0xFF000000u, 0xFFFFFFFFu];
        blender.Push(a, version: 1);

        uint[] destination = new uint[2];
        blender.Compose(blend: true, destination);

        Assert.True(blender.HasFrame);
        Assert.Equal(2, blender.PixelCount);
        Assert.Equal(a, destination);
    }

    [Fact]
    public void TwoVersions_ComposeWithBlendEqualsBlendFrames50()
    {
        FrameBlender blender = new();
        uint[] a = [0xFF000000u, 0xFF49003Cu, 0xFF102030u];
        uint[] b = [0xFFFFFFFFu, 0xFFFF9AFFu, 0xFF102030u];
        blender.Push(a, version: 1);
        blender.Push(b, version: 2);

        uint[] expected = new uint[3];
        PngFrameExporter.BlendFrames50(a, b, expected);
        uint[] destination = new uint[3];
        blender.Compose(blend: true, destination);

        Assert.Equal(expected, destination);
    }

    [Fact]
    public void TwoVersions_ComposeWithoutBlendReturnsLatest()
    {
        FrameBlender blender = new();
        uint[] a = [0xFF000000u, 0xFF000000u];
        uint[] b = [0xFFFFFFFFu, 0xFF7F7F7Fu];
        blender.Push(a, version: 1);
        blender.Push(b, version: 2);

        uint[] destination = new uint[2];
        blender.Compose(blend: false, destination);

        Assert.Equal(b, destination);
    }

    [Fact]
    public void SameVersionPushedAgain_KeepsBlendOfPreviousAndLatest()
    {
        FrameBlender blender = new();
        uint[] a = [0xFF000000u];
        uint[] b = [0xFFFFFFFFu];
        blender.Push(a, version: 1);
        blender.Push(b, version: 2);
        blender.Push(b, version: 2);

        uint[] expected = new uint[1];
        PngFrameExporter.BlendFrames50(a, b, expected);
        uint[] destination = new uint[1];
        blender.Compose(blend: true, destination);

        Assert.Equal(expected, destination);
    }

    [Fact]
    public void Reset_ClearsFrame()
    {
        FrameBlender blender = new();
        blender.Push([0xFF000000u, 0xFF000000u], version: 1);

        blender.Reset();

        Assert.False(blender.HasFrame);
        Assert.Equal(0, blender.PixelCount);
    }

    [Fact]
    public void SizeChange_DoesNotBlendWithOldFrame()
    {
        FrameBlender blender = new();
        blender.Push([0xFF000000u, 0xFF000000u], version: 1);
        uint[] b = [0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu];
        blender.Push(b, version: 2);

        uint[] destination = new uint[3];
        blender.Compose(blend: true, destination);

        Assert.Equal(3, blender.PixelCount);
        Assert.Equal(b, destination);
    }
}
