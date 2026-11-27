using System.Runtime.CompilerServices;

namespace WpfApp4.RasterDisplay.Glyphs;

/// <summary>
/// Unified, immutable 1-bit monochrome bitmap glyph atlas in ASCII/CP437 code-point space (0..255).
/// Each glyph row is stored MSB-first (bit 7 = leftmost pixel) for zero-allocation raster blitting.
/// </summary>
public sealed class RasterGlyphFont
{
    private readonly byte[] _bitmapData;

    public RasterGlyphFont(
        string id,
        string name,
        string sourceFormat,
        string fileName,
        int glyphWidth,
        int glyphHeight,
        int glyphCount,
        byte[] bitmapData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFormat);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(bitmapData);

        if (glyphWidth is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(glyphWidth), glyphWidth, "GlyphWidth must be between 1 and 32.");
        }

        if (glyphHeight is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(glyphHeight), glyphHeight, "GlyphHeight must be between 1 and 32.");
        }

        if (glyphCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(glyphCount), glyphCount, "GlyphCount must be positive.");
        }

        int bytesPerRow = (glyphWidth + 7) >> 3;
        int bytesPerGlyph = bytesPerRow * glyphHeight;
        int expectedLength = glyphCount * bytesPerGlyph;

        if (bitmapData.Length < expectedLength)
        {
            throw new ArgumentException($"Bitmap data length {bitmapData.Length} is smaller than expected {expectedLength} bytes.", nameof(bitmapData));
        }

        Id = id;
        Name = name;
        SourceFormat = sourceFormat;
        FileName = fileName;
        GlyphWidth = glyphWidth;
        GlyphHeight = glyphHeight;
        BytesPerRow = bytesPerRow;
        BytesPerGlyph = bytesPerGlyph;
        GlyphCount = glyphCount;
        _bitmapData = bitmapData;
    }

    public string Id { get; }

    public string Name { get; }

    public string SourceFormat { get; }

    public string FileName { get; }

    public int GlyphWidth { get; }

    public int GlyphHeight { get; }

    public int BytesPerRow { get; }

    public int BytesPerGlyph { get; }

    public int GlyphCount { get; }

    public ReadOnlyMemory<byte> BitmapData => _bitmapData;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<byte> GetGlyphRows(int codePoint)
    {
        int index = (uint)codePoint < (uint)GlyphCount ? codePoint : (byte)'?';
        if ((uint)index >= (uint)GlyphCount)
        {
            index = 0;
        }

        return _bitmapData.AsSpan(index * BytesPerGlyph, BytesPerGlyph);
    }
}
