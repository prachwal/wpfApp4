namespace Embersail.Core.Video;

/// <summary>Rectangle of changed pixels, expressed in pixels with an exclusive end.</summary>
public readonly struct DirtyRegion
{
    /// <summary>Initializes a new instance of the <see cref="DirtyRegion"/> struct.</summary>
    /// <param name="x">The left pixel column.</param>
    /// <param name="y">The top pixel row.</param>
    /// <param name="width">The rectangle width in pixels.</param>
    /// <param name="height">The rectangle height in pixels.</param>
    public DirtyRegion(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>Gets the left pixel column.</summary>
    public int X { get; }

    /// <summary>Gets the top pixel row.</summary>
    public int Y { get; }

    /// <summary>Gets the rectangle width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the rectangle height in pixels.</summary>
    public int Height { get; }
}
