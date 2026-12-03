using WpfApp4.RasterDisplay;
using WpfApp4.Services;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// The CRT look of the raster display, in managed code (no shader build step): colour bleed and saturation from
/// <see cref="CrtColorFilter"/>, then scanlines that darken every second row. Strength 0 leaves the picture unchanged.
/// </summary>
internal static class RasterCrtEffect
{
    // perf-todo: scalar per pixel on the rows it darkens; the bleed pass is CrtColorFilter (about 1.5 ms per 384x272 frame).
    public static void Apply(Span<uint> pixels, int width, int height, int strength)
    {
        if (strength <= 0 || width <= 0 || height <= 0)
        {
            return;
        }

        int clamped = Math.Clamp(strength, 0, RasterDisplayConfig.MaxCrtStrength);
        CrtColorFilter.Apply(pixels, width, clamped, clamped, CrtColorFilter.NeutralSaturation);

        // 256 = unchanged; a full-strength scanline keeps half its brightness.
        int dim = 256 - clamped * 128 / RasterDisplayConfig.MaxCrtStrength;
        for (int y = 1; y < height; y += 2)
        {
            Span<uint> row = pixels.Slice(y * width, width);
            for (int x = 0; x < row.Length; x++)
            {
                uint p = row[x];
                int r = (int)((p >> 16) & 0xFF) * dim >> 8;
                int g = (int)((p >> 8) & 0xFF) * dim >> 8;
                int b = (int)(p & 0xFF) * dim >> 8;
                row[x] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
            }
        }
    }
}
