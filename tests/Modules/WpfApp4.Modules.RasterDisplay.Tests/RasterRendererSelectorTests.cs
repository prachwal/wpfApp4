using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

/// <summary>Fallback rules of the shader renderer. The GPU path itself cannot be unit tested; these cover the choice.</summary>
public sealed class RasterRendererSelectorTests
{
    private static readonly RasterShaderCapabilities AllAvailable = new(SharpScaleBuilt: true, CrtBuilt: true, PixelShader2: true, PixelShader3: true);

    [Fact]
    public void ManagedRequested_IsAlwaysManaged()
    {
        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Managed, RasterFilterMode.SharpBilinear, 50, AllAvailable);

        Assert.Equal(RasterRendererMode.Managed, selection.Mode);
        Assert.Equal(RasterRendererReason.ManagedRequested, selection.Reason);
    }

    [Theory]
    [InlineData(RasterFilterMode.NearestNeighbor)]
    [InlineData(RasterFilterMode.Linear)]
    public void ShaderRequested_WithAnotherFilter_FallsBackToManaged(RasterFilterMode filter)
    {
        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, filter, 0, AllAvailable);

        Assert.Equal(RasterRendererMode.Managed, selection.Mode);
        Assert.Equal(RasterRendererReason.FilterNotSharpBilinear, selection.Reason);
    }

    [Fact]
    public void ShaderRequested_WithoutPixelShader2_FallsBackToManaged()
    {
        RasterShaderCapabilities caps = AllAvailable with { PixelShader2 = false };

        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, RasterFilterMode.SharpBilinear, 0, caps);

        Assert.Equal(RasterRendererMode.Managed, selection.Mode);
        Assert.Equal(RasterRendererReason.GpuNoPixelShader2, selection.Reason);
    }

    [Fact]
    public void ShaderRequested_WithoutSharpScaleBinary_FallsBackToManaged()
    {
        RasterShaderCapabilities caps = AllAvailable with { SharpScaleBuilt = false };

        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, RasterFilterMode.SharpBilinear, 0, caps);

        Assert.Equal(RasterRendererMode.Managed, selection.Mode);
        Assert.Equal(RasterRendererReason.ShaderNotBuilt, selection.Reason);
    }

    [Fact]
    public void ShaderRequested_WithCrtButNoPixelShader3_FallsBackToManagedInsteadOfDroppingTheCrtLook()
    {
        RasterShaderCapabilities caps = AllAvailable with { PixelShader3 = false };

        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, RasterFilterMode.SharpBilinear, 40, caps);

        Assert.Equal(RasterRendererMode.Managed, selection.Mode);
        Assert.Equal(RasterRendererReason.CrtNeedsPixelShader3, selection.Reason);
    }

    [Fact]
    public void ShaderRequested_WithCrtButCrtBinaryMissing_FallsBackToManaged()
    {
        RasterShaderCapabilities caps = AllAvailable with { CrtBuilt = false };

        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, RasterFilterMode.SharpBilinear, 40, caps);

        Assert.Equal(RasterRendererMode.Managed, selection.Mode);
        Assert.Equal(RasterRendererReason.ShaderNotBuilt, selection.Reason);
    }

    [Fact]
    public void ShaderRequested_WithSharpScaleOnly_IsActiveWhenCrtIsOff()
    {
        // CRT off needs only the sharp-scale shader, so a missing CRT binary or 3.0 support does not matter.
        RasterShaderCapabilities caps = new(SharpScaleBuilt: true, CrtBuilt: false, PixelShader2: true, PixelShader3: false);

        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, RasterFilterMode.SharpBilinear, 0, caps);

        Assert.Equal(RasterRendererMode.Shader, selection.Mode);
        Assert.Equal(RasterRendererReason.ShaderActive, selection.Reason);
    }

    [Fact]
    public void ShaderRequested_WithEverythingAvailable_IsActive()
    {
        RasterRendererSelection selection = RasterRendererSelector.Resolve(RasterRendererMode.Shader, RasterFilterMode.SharpBilinear, 100, AllAvailable);

        Assert.Equal(RasterRendererMode.Shader, selection.Mode);
        Assert.Equal(RasterRendererReason.ShaderActive, selection.Reason);
    }
}
