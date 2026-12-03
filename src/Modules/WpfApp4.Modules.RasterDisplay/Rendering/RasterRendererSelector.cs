using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>What this build and this graphics adapter offer to the shader renderer.</summary>
internal readonly record struct RasterShaderCapabilities(bool SharpScaleBuilt, bool CrtBuilt, bool PixelShader2, bool PixelShader3);

/// <summary>The renderer that draws the raster display, and why.</summary>
internal readonly record struct RasterRendererSelection(RasterRendererMode Mode, RasterRendererReason Reason);

/// <summary>
/// Chooses the renderer for a requested mode. Pure: the GPU and build facts come in as <see cref="RasterShaderCapabilities"/>,
/// so the fallback rules can be tested without a graphics device. Shaders only do the sharp-bilinear look (SharpScale, or
/// Crt when the CRT look is on); everything else stays on the managed renderer.
/// </summary>
internal static class RasterRendererSelector
{
    public static RasterRendererSelection Resolve(
        RasterRendererMode requested,
        RasterFilterMode filter,
        int crtStrength,
        RasterShaderCapabilities capabilities)
    {
        if (requested != RasterRendererMode.Shader)
        {
            return Managed(RasterRendererReason.ManagedRequested);
        }

        if (filter != RasterFilterMode.SharpBilinear)
        {
            return Managed(RasterRendererReason.FilterNotSharpBilinear);
        }

        if (!capabilities.PixelShader2)
        {
            return Managed(RasterRendererReason.GpuNoPixelShader2);
        }

        if (crtStrength > 0)
        {
            if (!capabilities.PixelShader3)
            {
                return Managed(RasterRendererReason.CrtNeedsPixelShader3);
            }

            if (!capabilities.CrtBuilt)
            {
                return Managed(RasterRendererReason.ShaderNotBuilt);
            }
        }
        else if (!capabilities.SharpScaleBuilt)
        {
            return Managed(RasterRendererReason.ShaderNotBuilt);
        }

        return new RasterRendererSelection(RasterRendererMode.Shader, RasterRendererReason.ShaderActive);
    }

    private static RasterRendererSelection Managed(RasterRendererReason reason) => new(RasterRendererMode.Managed, reason);
}
