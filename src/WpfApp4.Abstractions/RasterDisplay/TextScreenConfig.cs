using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.RasterDisplay;

/// <summary>
/// Text-mode screen geometry defined in character cells (Columns × Rows) and target display aspect ratio.
/// Automatically derives exact framebuffer pixel dimensions and pixel aspect ratio (PAR) for any <see cref="RasterGlyphFont"/>.
/// </summary>
public sealed record TextScreenConfig
{
    public const int MinColumns = 1;
    public const int MaxColumns = 256;
    public const int MinRows = 1;
    public const int MaxRows = 128;

    public int Columns { get; init; } = 80;

    public int Rows { get; init; } = 25;

    public double TargetDisplayAspectX { get; init; } = 4.0;

    public double TargetDisplayAspectY { get; init; } = 3.0;

    public int BorderHorizontalPixels { get; init; }

    public int BorderVerticalPixels { get; init; }

    public double TargetDisplayAspectRatio => TargetDisplayAspectX / TargetDisplayAspectY;

    public void Validate()
    {
        if (Columns is < MinColumns or > MaxColumns)
        {
            throw new ArgumentOutOfRangeException(nameof(Columns), Columns, $"Columns must be between {MinColumns} and {MaxColumns}.");
        }

        if (Rows is < MinRows or > MaxRows)
        {
            throw new ArgumentOutOfRangeException(nameof(Rows), Rows, $"Rows must be between {MinRows} and {MaxRows}.");
        }

        if (!double.IsFinite(TargetDisplayAspectX) || TargetDisplayAspectX <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(TargetDisplayAspectX), TargetDisplayAspectX, "TargetDisplayAspectX must be a finite positive number.");
        }

        if (!double.IsFinite(TargetDisplayAspectY) || TargetDisplayAspectY <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(TargetDisplayAspectY), TargetDisplayAspectY, "TargetDisplayAspectY must be a finite positive number.");
        }

        if (BorderHorizontalPixels < 0 || BorderVerticalPixels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(BorderHorizontalPixels), "Border pixel margins must be non-negative.");
        }
    }

    /// <summary>
    /// Computes the exact pixel-level <see cref="RasterDisplayConfig"/> required to render
    /// <see cref="Columns"/> × <see cref="Rows"/> cells of <paramref name="font"/> while
    /// preserving <see cref="TargetDisplayAspectRatio"/>.
    /// </summary>
    public RasterDisplayConfig ToRasterConfig(RasterGlyphFont font, RasterDisplayConfig baseConfig)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(baseConfig);
        Validate();

        int fbWidth = Columns * font.GlyphWidth + BorderHorizontalPixels * 2;
        int fbHeight = Rows * font.GlyphHeight + BorderVerticalPixels * 2;

        // Solve (fbWidth * parX) / (fbHeight * parY) = TargetDisplayAspectX / TargetDisplayAspectY
        double parX = TargetDisplayAspectX * fbHeight;
        double parY = TargetDisplayAspectY * fbWidth;

        // Reduce integer ratios cleanly (e.g. 1600:1920 -> 5:6, 960:2400 -> 2:5)
        if (Math.Abs(parX - Math.Round(parX)) < 1e-6 && Math.Abs(parY - Math.Round(parY)) < 1e-6)
        {
            long ix = (long)Math.Round(parX);
            long iy = (long)Math.Round(parY);
            long gcd = GreatestCommonDivisor(ix, iy);
            if (gcd > 1)
            {
                parX = ix / gcd;
                parY = iy / gcd;
            }
        }

        RasterDisplayConfig result = baseConfig with
        {
            Width = fbWidth,
            Height = fbHeight,
            PixelAspectX = parX,
            PixelAspectY = parY,
            PixelFormat = RasterPixelFormat.Bgra32,
            CropLeft = 0,
            CropTop = 0,
            CropRight = 0,
            CropBottom = 0,
            TextScreen = this
        };

        result.Validate();
        return result;
    }

    private static long GreatestCommonDivisor(long a, long b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            long t = a % b;
            a = b;
            b = t;
        }

        return a == 0 ? 1 : a;
    }
}
