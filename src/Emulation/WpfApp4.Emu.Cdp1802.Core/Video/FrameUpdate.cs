namespace Embersail.Core.Video;

/// <summary>Immutable frame payload handed from an emulated display to a renderer.</summary>
public sealed class FrameUpdate
{
    /// <summary>Initializes a new instance of the <see cref="FrameUpdate"/> class.</summary>
    /// <param name="epoch">The presentation epoch of the frame.</param>
    /// <param name="version">The image version within the epoch.</param>
    /// <param name="width">The frame width in pixels.</param>
    /// <param name="height">The frame height in pixels.</param>
    /// <param name="format">The pixel encoding.</param>
    /// <param name="dirtyRegions">The changed rectangles.</param>
    /// <param name="pixels">The pixel bytes, copied by the constructor.</param>
    public FrameUpdate(
        long epoch,
        long version,
        int width,
        int height,
        PixelFormat format,
        IReadOnlyList<DirtyRegion> dirtyRegions,
        ReadOnlySpan<byte> pixels)
    {
        ArgumentNullException.ThrowIfNull(dirtyRegions);
        Epoch = epoch;
        Version = version;
        Width = width;
        Height = height;
        Format = format;
        DirtyRegions = dirtyRegions.ToArray();
        Pixels = pixels.ToArray();
    }

    /// <summary>Gets the presentation epoch.</summary>
    public long Epoch { get; }

    /// <summary>Gets the image version within the epoch.</summary>
    public long Version { get; }

    /// <summary>Gets the frame width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the frame height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the pixel encoding.</summary>
    public PixelFormat Format { get; }

    /// <summary>Gets the row stride in bytes.</summary>
    public int Stride => MonochromeBitmap.Stride(Width);

    /// <summary>Gets the changed rectangles, ordered from the top of the screen.</summary>
    public ReadOnlyMemory<DirtyRegion> DirtyRegions { get; }

    /// <summary>Gets the full pixel buffer copy.</summary>
    public ReadOnlyMemory<byte> Pixels { get; }
}
