namespace WpfApp4.RasterDisplay;

/// <summary>
/// Procedural scenes the raster display can generate without any ROM or binary asset.
/// </summary>
public enum RasterTestPattern
{
    /// <summary>
    /// Animated plasma rendered directly into the BGRA32 write buffer (zero-copy path).
    /// </summary>
    PlasmaBgra32 = 0,

    /// <summary>
    /// Aspect calibration pattern with a PAR-compensated circle, pixel checkerboard, and SMPTE-like bars.
    /// When pixel geometry is configured accurately, the center circle appears perfectly round.
    /// </summary>
    AspectCalibrationGrid = 1,

    /// <summary>
    /// Animated 8-bit palette-indexed waves exercising the 256-entry LUT expansion path.
    /// </summary>
    PaletteCycleIndexed8 = 2,

    /// <summary>
    /// Animated 16-bit RGB565 gradient exercising the AVX2/SSE2 SIMD expansion path.
    /// </summary>
    Rgb565Gradient = 3,

    /// <summary>
    /// Colour bars and a grey band scrolling sideways, one frame step per frame (checks motion and tearing).
    /// </summary>
    ScrollingBars = 4,

    /// <summary>
    /// The scrolling bars shown <c>DelayFrames</c> frames late: a delay line of whole frames, so the lag is visible.
    /// </summary>
    DelayedScene = 5
}
