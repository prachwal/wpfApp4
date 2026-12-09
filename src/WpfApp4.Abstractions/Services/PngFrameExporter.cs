using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfApp4.Services;

/// <summary>
/// Shared PNG framebuffer exporter and fast in-place monitor phosphor filter for all emulators.
/// </summary>
public static class PngFrameExporter
{
    public static bool SaveBgra32(string filePath, uint[] pixels, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(filePath) || width <= 0 || height <= 0 || pixels.Length < width * height)
        {
            return false;
        }

        string fullPath = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        double dpiY = 96.0 * (height * 4.0) / (width * 3.0);
        BitmapSource bitmap = BitmapSource.Create(width, height, 96.0, dpiY, PixelFormats.Bgra32, null, pixels, width * 4);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream fs = File.Create(fullPath);
        encoder.Save(fs);
        return true;
    }

    /// <summary>
    /// Applies an in-place CRT phosphor tint (Green, Amber, or Monochrome) to a BGRA32 framebuffer.
    /// Zero allocations; no-op when <paramref name="mode"/> is <see cref="MonitorPhosphorMode.Color"/>.
    /// </summary>
    public static void ApplyPhosphorFilter(Span<uint> bgra, MonitorPhosphorMode mode)
    {
        if (mode == MonitorPhosphorMode.Color)
        {
            return;
        }

        for (int i = 0; i < bgra.Length; i++)
        {
            uint p = bgra[i];
            uint b = p & 0xFF;
            uint g = (p >> 8) & 0xFF;
            uint r = (p >> 16) & 0xFF;
            uint luma = (r * 77 + g * 150 + b * 29) >> 8;

            bgra[i] = mode switch
            {
                MonitorPhosphorMode.Green => 0xFF000000u | ((luma >> 3) << 16) | (luma << 8) | (luma >> 3),
                MonitorPhosphorMode.Amber => 0xFF000000u | (luma << 16) | (((luma * 176) >> 8) << 8) | (luma >> 4),
                MonitorPhosphorMode.Monochrome => 0xFF000000u | (luma << 16) | (luma << 8) | luma,
                _ => p
            };
        }
    }

    /// <summary>
    /// Blends two consecutive BGRA32 frames (50/50 temporal CRT phosphor persistence) using branchless SWAR arithmetic.
    /// Eliminates 50/60 Hz flicker and turns temporal anti-aliasing (e.g. AltirraOS splash, interlace/FLI) into smooth halftones.
    /// Zero allocations.
    /// </summary>
    public static void BlendFrames50(ReadOnlySpan<uint> previous, ReadOnlySpan<uint> current, Span<uint> destination)
    {
        int count = Math.Min(destination.Length, Math.Min(previous.Length, current.Length));
        for (int i = 0; i < count; i++)
        {
            uint a = previous[i];
            uint b = current[i];
            uint avg = ((a & 0xFEFEFEFEu) >> 1) + ((b & 0xFEFEFEFEu) >> 1) + (a & b & 0x01010101u);
            destination[i] = avg | 0xFF000000u;
        }
    }

    /// <summary>
    /// Applies exponential CRT phosphor decay (afterglow) across consecutive BGRA32 frames.
    /// Zero allocations.
    /// </summary>
    // perf-reviewed 2026-12-09: zero allocations, single linear pass with integer fixed-point decay (* decay256 >> 8);
    // early return when clamped decayPercent == 0 costs one comparison.
    public static void ApplyPhosphorDecay(Span<uint> current, Span<uint> afterglow, int decayPercent)
    {
        int clamped = Math.Clamp(decayPercent, 0, 100);
        if (clamped == 0)
        {
            return;
        }

        int decay256 = Math.Clamp(clamped * 235 / 100, 1, 235);
        int count = Math.Min(current.Length, afterglow.Length);
        for (int i = 0; i < count; i++)
        {
            uint curr = current[i];
            uint prev = afterglow[i];

            uint cr = (curr >> 16) & 0xFF;
            uint cg = (curr >> 8) & 0xFF;
            uint cb = curr & 0xFF;

            uint dr = (((prev >> 16) & 0xFF) * (uint)decay256) >> 8;
            uint dg = (((prev >> 8) & 0xFF) * (uint)decay256) >> 8;
            uint db = ((prev & 0xFF) * (uint)decay256) >> 8;

            uint r = Math.Max(cr, dr);
            uint g = Math.Max(cg, dg);
            uint b = Math.Max(cb, db);

            uint result = 0xFF000000u | (r << 16) | (g << 8) | b;
            current[i] = result;
            afterglow[i] = result;
        }
    }
}
