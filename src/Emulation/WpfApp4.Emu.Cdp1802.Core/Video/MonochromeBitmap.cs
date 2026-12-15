namespace Embersail.Core.Video;

/// <summary>Geometry helper for row-major monochrome, MSB-first bitmaps.</summary>
public static class MonochromeBitmap
{
    /// <summary>Gets the number of bytes in a single row.</summary>
    /// <param name="width">The bitmap width in pixels.</param>
    /// <returns>The row stride in bytes.</returns>
    public static int Stride(int width)
    {
        if (width <= 0 || width % 8 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be a positive multiple of 8.");
        }

        return width / 8;
    }

    /// <summary>Gets the total number of bytes required by the bitmap.</summary>
    /// <param name="width">The bitmap width in pixels.</param>
    /// <param name="height">The bitmap height in pixels.</param>
    /// <returns>The bitmap size in bytes.</returns>
    public static int Size(int width, int height) => Stride(width) * height;

    /// <summary>Gets the byte offset of a pixel.</summary>
    /// <param name="width">The bitmap width in pixels.</param>
    /// <param name="x">The horizontal pixel index.</param>
    /// <param name="y">The vertical pixel index.</param>
    /// <returns>The byte offset of the pixel.</returns>
    public static int Offset(int width, int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        return (y * Stride(width)) + (x / 8);
    }

    /// <summary>Gets the bit mask selecting a pixel inside its byte.</summary>
    /// <param name="x">The horizontal pixel index.</param>
    /// <returns>The bit mask with the most significant bit first.</returns>
    public static byte Mask(int x)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        return (byte)(0x80 >> (x % 8));
    }

    /// <summary>Validates bitmap dimensions.</summary>
    /// <param name="width">The bitmap width in pixels.</param>
    /// <param name="height">The bitmap height in pixels.</param>
    public static void Validate(int width, int height)
    {
        if (width <= 0 || width % 8 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be a positive multiple of 8.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");
        }

        if ((long)Stride(width) * height > 65536)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Bitmap exceeds 64 KiB.");
        }
    }
}
