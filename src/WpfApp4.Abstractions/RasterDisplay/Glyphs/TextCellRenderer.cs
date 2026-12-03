namespace WpfApp4.RasterDisplay.Glyphs;

/// <summary>Draws a grid of character cells with a 1-bit font into a BGRA frame.</summary>
public static class TextCellRenderer
{
    /// <param name="cursorCell">Cell that gets a steady underline cursor on its two bottom rows, or -1.</param>
    public static void Render(
        RasterGlyphFont font, ReadOnlySpan<byte> cells, int columns, Span<uint> bgra,
        uint foreground, uint background, int cursorCell = -1)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        int width = columns * font.GlyphWidth;
        if (cells.Length % columns != 0 || bgra.Length != width * (cells.Length / columns) * font.GlyphHeight)
        {
            throw new ArgumentException("The frame does not match the cell grid.", nameof(bgra));
        }

        for (int cell = 0; cell < cells.Length; cell++)
        {
            ReadOnlySpan<byte> glyph = font.GetGlyphRows(cells[cell]);
            int left = cell % columns * font.GlyphWidth;
            int top = cell / columns * font.GlyphHeight;
            for (int y = 0; y < font.GlyphHeight; y++)
            {
                bool cursorRow = cell == cursorCell && y >= font.GlyphHeight - 2;
                int offset = ((top + y) * width) + left;
                if (font.BytesPerRow == 1)
                {
                    // 8 pixels or fewer: one byte per row (the common case, kept as it was).
                    int bits = cursorRow ? 0xFF : glyph[y];
                    for (int x = 0; x < font.GlyphWidth; x++)
                    {
                        bgra[offset + x] = (bits & (0x80 >> x)) != 0 ? foreground : background;
                    }

                    continue;
                }

                // Wider glyphs (e.g. the 10x10 DEC VT100 font) take BytesPerRow bytes per row, MSB first.
                int rowStart = y * font.BytesPerRow;
                for (int x = 0; x < font.GlyphWidth; x++)
                {
                    bool on = cursorRow || (glyph[rowStart + (x >> 3)] & (0x80 >> (x & 7))) != 0;
                    bgra[offset + x] = on ? foreground : background;
                }
            }
        }
    }
}
