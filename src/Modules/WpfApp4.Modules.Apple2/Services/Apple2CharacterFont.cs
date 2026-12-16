using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.Apple2.Services;

internal static class Apple2CharacterFont
{
    private const int CharacterCount = 64;
    private const int CharacterHeight = 8;
    private const byte PixelMask = 0xFE;

    public static RasterGlyphFont Create(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 2048) throw new ArgumentException("Apple II character ROM must be 2 KiB.", nameof(rom));

        byte[] glyphs = new byte[256 * CharacterHeight];
        for (int code = 0; code < 256; code++)
        {
            int glyph = code & (CharacterCount - 1);
            bool inverse = code < 0x80;
            for (int row = 0; row < CharacterHeight; row++)
            {
                byte source = rom[glyph * CharacterHeight + row];
                byte pixels = (byte)((source & 0x7F) << 1);
                glyphs[code * CharacterHeight + row] = inverse ? (byte)(pixels ^ PixelMask) : pixels;
            }
        }

        // Apple II Reference Manual (1979), video character generator encoding.
        return new RasterGlyphFont("apple2-341-0036", "Apple II Character ROM", "341-0036 ROM", "character.rom",
            glyphWidth: 7, glyphHeight: CharacterHeight, glyphCount: 256, glyphs);
    }

    public static RasterGlyphFont CreateFallback()
    {
        RasterGlyphFont source = BuiltInRetroFont.Instance;
        byte[] glyphs = new byte[256 * CharacterHeight];
        for (int code = 0; code < 256; code++)
        {
            int appleGlyph = code & (CharacterCount - 1);
            int sourceCode = appleGlyph < 0x20 ? appleGlyph + 0x40 : appleGlyph;
            ReadOnlySpan<byte> sourceRows = source.GetGlyphRows(sourceCode);
            bool inverse = code < 0x80;
            for (int row = 0; row < CharacterHeight; row++)
            {
                byte sourcePixels = sourceRows[row * 2];
                byte pixels = 0;
                for (int column = 0; column < 7; column++)
                {
                    int sourceColumn = column * source.GlyphWidth / 7;
                    if ((sourcePixels & (0x80 >> sourceColumn)) != 0) pixels |= (byte)(0x80 >> column);
                }
                glyphs[code * CharacterHeight + row] = inverse ? (byte)(pixels ^ PixelMask) : pixels;
            }
        }

        return new RasterGlyphFont("apple2-fallback-7x8", "Apple II fallback", "Spleen 8x16 scaled to 7x8",
            "spleen-8x16.psfu", glyphWidth: 7, glyphHeight: CharacterHeight, glyphCount: 256, glyphs);
    }
}
