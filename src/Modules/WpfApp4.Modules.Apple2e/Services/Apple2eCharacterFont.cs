using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.Apple2e.Services;

internal static class Apple2eCharacterFont
{
    private const int CharacterHeight = 8;

    public static (RasterGlyphFont Primary, RasterGlyphFont Alternate) Create(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 4096) throw new ArgumentException("Apple IIe Enhanced Video ROM must be 4 KiB.", nameof(rom));

        var primary = BuildSet(rom.AsSpan(0, 2048), "apple2e-video-primary", "Apple IIe Primary Font");
        var alternate = BuildSet(rom.AsSpan(2048, 2048), "apple2e-video-alt", "Apple IIe Alternate (MouseText) Font");
        return (primary, alternate);
    }

    public static (RasterGlyphFont Primary, RasterGlyphFont Alternate) CreateFallback()
    {
        RasterGlyphFont source = BuiltInRetroFont.Instance;
        byte[] glyphs = new byte[256 * CharacterHeight];
        for (int code = 0; code < 256; code++)
        {
            int ascii = code & 0x7F;
            int sourceCode = ascii < 0x20 ? ascii + 0x40 : ascii;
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
                glyphs[code * CharacterHeight + row] = inverse ? (byte)(pixels ^ 0xFE) : pixels;
            }
        }

        var font = new RasterGlyphFont("apple2e-fallback-7x8", "Apple IIe fallback", "Spleen 8x16 scaled to 7x8",
            "spleen-8x16.psfu", glyphWidth: 7, glyphHeight: CharacterHeight, glyphCount: 256, glyphs);
        return (font, font);
    }

    private static RasterGlyphFont BuildSet(ReadOnlySpan<byte> romBank, string id, string name)
    {
        byte[] glyphs = new byte[256 * CharacterHeight];
        for (int code = 0; code < 256; code++)
        {
            for (int row = 0; row < CharacterHeight; row++)
            {
                // 342-0265-A outputs active-low bits, LSB = leftmost pixel (bit 0..6).
                byte activeHigh = (byte)(~romBank[code * CharacterHeight + row] & 0x7F);
                byte msbAligned = 0;
                for (int col = 0; col < 7; col++)
                {
                    if ((activeHigh & (1 << col)) != 0) msbAligned |= (byte)(0x80 >> col);
                }
                glyphs[code * CharacterHeight + row] = msbAligned;
            }
        }

        return new RasterGlyphFont(id, name, "342-0265-A ROM", "apple2e_video.rom",
            glyphWidth: 7, glyphHeight: CharacterHeight, glyphCount: 256, glyphs);
    }
}
