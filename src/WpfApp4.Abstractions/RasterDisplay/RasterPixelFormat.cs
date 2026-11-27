namespace WpfApp4.RasterDisplay;

/// <summary>
/// Supported input framebuffer pixel formats for the raster display surface.
/// </summary>
public enum RasterPixelFormat
{
    /// <summary>
    /// 32-bit BGRA (4 bytes per pixel, native WPF WriteableBitmap layout, zero-conversion blit).
    /// </summary>
    Bgra32 = 0,

    /// <summary>
    /// 8-bit palette-indexed format expanded via a 256-entry BGRA32 lookup table.
    /// </summary>
    Indexed8 = 1,

    /// <summary>
    /// 16-bit packed RGB565 (5-bit red, 6-bit green, 5-bit blue) expanded via SIMD/unsafe blitter.
    /// </summary>
    Rgb565 = 2
}
