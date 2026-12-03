using System.Runtime.CompilerServices;

namespace WpfApp4.RasterDisplay;

/// <summary>
/// Immutable configuration describing target raster resolution, pixel geometry (PAR),
/// overscan crop, rotation, scaling, and filtering.
/// </summary>
public sealed record RasterDisplayConfig
{
    public const int MinDimension = 1;
    public const int MaxDimension = 8192;

    public int Width { get; init; } = 320;

    public int Height { get; init; } = 200;

    /// <summary>
    /// Horizontal pixel aspect proportion (numerator of PAR = PixelAspectX / PixelAspectY).
    /// </summary>
    public double PixelAspectX { get; init; } = 5.0;

    /// <summary>
    /// Vertical pixel aspect proportion (denominator of PAR = PixelAspectX / PixelAspectY).
    /// </summary>
    public double PixelAspectY { get; init; } = 6.0;

    public RasterPixelFormat PixelFormat { get; init; } = RasterPixelFormat.Bgra32;

    public RasterScalingMode ScalingMode { get; init; } = RasterScalingMode.Fit;

    public RasterFilterMode FilterMode { get; init; } = RasterFilterMode.NearestNeighbor;

    public RasterRotation Rotation { get; init; } = RasterRotation.None;

    public RasterMonitorMode MonitorMode { get; init; } = RasterMonitorMode.Color;

    /// <summary>Requested renderer; the one used is resolved by the raster viewport (see <see cref="RasterRendererMode"/>).</summary>
    public RasterRendererMode Renderer { get; init; } = RasterRendererMode.Managed;

    public const int MaxCrtStrength = 100;

    /// <summary>
    /// CRT look strength, 0 (off, default) to <see cref="MaxCrtStrength"/>: scanlines and horizontal colour bleed.
    /// </summary>
    public int CrtStrength { get; init; }

    /// <summary>
    /// Optional character-cell resolution configuration (e.g. 80×25, 80×24, 40×25) for text-mode screens.
    /// </summary>
    public TextScreenConfig? TextScreen { get; init; }

    public int CropLeft { get; init; }

    public int CropTop { get; init; }

    public int CropRight { get; init; }

    public int CropBottom { get; init; }

    public int VisibleWidth
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Width - CropLeft - CropRight;
    }

    public int VisibleHeight
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Height - CropTop - CropBottom;
    }

    public bool IsQuarterTurn
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Rotation is RasterRotation.Rotate90 or RasterRotation.Rotate270;
    }

    public int OutputWidth
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => IsQuarterTurn ? VisibleHeight : VisibleWidth;
    }

    public int OutputHeight
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => IsQuarterTurn ? VisibleWidth : VisibleHeight;
    }

    /// <summary>
    /// Effective pixel aspect ratio (width / height of a single pixel) before rotation.
    /// </summary>
    public double PixelAspectRatio
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => PixelAspectX / PixelAspectY;
    }

    /// <summary>
    /// Effective display aspect ratio (width / height) after applying crop, PAR, and rotation.
    /// </summary>
    public double DisplayAspectRatio
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            double effParX = IsQuarterTurn ? PixelAspectY : PixelAspectX;
            double effParY = IsQuarterTurn ? PixelAspectX : PixelAspectY;
            return (OutputWidth * effParX) / (OutputHeight * effParY);
        }
    }

    public void Validate()
    {
        if (Width is < MinDimension or > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(Width), Width, $"Width must be between {MinDimension} and {MaxDimension}.");
        }

        if (Height is < MinDimension or > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(Height), Height, $"Height must be between {MinDimension} and {MaxDimension}.");
        }

        if (!double.IsFinite(PixelAspectX) || PixelAspectX <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(PixelAspectX), PixelAspectX, "PixelAspectX must be a finite positive number.");
        }

        if (!double.IsFinite(PixelAspectY) || PixelAspectY <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(PixelAspectY), PixelAspectY, "PixelAspectY must be a finite positive number.");
        }

        if (CropLeft < 0 || CropTop < 0 || CropRight < 0 || CropBottom < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(CropLeft), "Crop margins must be non-negative.");
        }

        if (CropLeft + CropRight >= Width)
        {
            throw new ArgumentOutOfRangeException(nameof(CropRight), "Horizontal crop must leave at least 1 visible pixel.");
        }

        if (CropTop + CropBottom >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(CropBottom), "Vertical crop must leave at least 1 visible pixel.");
        }

        if (CrtStrength is < 0 or > MaxCrtStrength)
        {
            throw new ArgumentOutOfRangeException(nameof(CrtStrength), CrtStrength, $"CrtStrength must be between 0 and {MaxCrtStrength}.");
        }

        TextScreen?.Validate();
    }
}
