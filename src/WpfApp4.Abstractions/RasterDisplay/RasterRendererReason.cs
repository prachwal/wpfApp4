namespace WpfApp4.RasterDisplay;

/// <summary>Why the raster display draws with the renderer it does (see <see cref="RasterRendererMode"/>).</summary>
public enum RasterRendererReason
{
    /// <summary>The managed renderer was requested.</summary>
    ManagedRequested = 0,

    /// <summary>The shader renderer is drawing the picture.</summary>
    ShaderActive = 1,

    /// <summary>Shaders only do sharp bilinear; another filter is selected.</summary>
    FilterNotSharpBilinear = 2,

    /// <summary>The shader binaries were not built (no Windows SDK fxc at build time), so managed is used.</summary>
    ShaderNotBuilt = 3,

    /// <summary>The graphics adapter does not run pixel shader 2.0 (WPF software rendering).</summary>
    GpuNoPixelShader2 = 4,

    /// <summary>The CRT look needs pixel shader 3.0 and the graphics adapter does not run it.</summary>
    CrtNeedsPixelShader3 = 5
}
