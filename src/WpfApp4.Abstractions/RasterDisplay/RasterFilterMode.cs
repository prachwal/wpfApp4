namespace WpfApp4.RasterDisplay;

/// <summary>
/// Sampling filter applied when scaling the raster framebuffer to the viewport.
/// </summary>
public enum RasterFilterMode
{
    /// <summary>
    /// Sharp nearest-neighbor pixel sampling (ideal for retro pixel art and emulators).
    /// </summary>
    NearestNeighbor = 0,

    /// <summary>
    /// Bilinear interpolation for smoother non-integer scaling.
    /// </summary>
    Linear = 1
}
