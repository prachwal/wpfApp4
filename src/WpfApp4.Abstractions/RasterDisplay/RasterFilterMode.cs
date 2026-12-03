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
    Linear = 1,

    /// <summary>
    /// Sharp bilinear: whole source pixels stay sharp and only a thin seam blends neighbours. The picture is scaled to
    /// the device size on the CPU (managed renderer) or on the GPU (shader renderer, see <see cref="RasterRendererMode"/>).
    /// </summary>
    SharpBilinear = 2
}
