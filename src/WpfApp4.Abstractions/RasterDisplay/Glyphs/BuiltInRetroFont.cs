using System.IO;

namespace WpfApp4.RasterDisplay.Glyphs;

/// <summary>
/// Spleen 8x16 (BSD-2-Clause, see Assets/Fonts/Spleen), the only font shipped with the repository,
/// so that text screens work on a clean checkout. Every other font comes from the local roms/ folder.
/// </summary>
public static class BuiltInRetroFont
{
    private const string ResourceName = "WpfApp4.Fonts.spleen-8x16.psfu";
    private const int Psf1HeaderBytes = 4;
    private const int GlyphBytes = 16;

    private static readonly Lazy<RasterGlyphFont> Font = new(Load);

    public static RasterGlyphFont Instance => Font.Value;

    private static RasterGlyphFont Load()
    {
        using Stream stream = typeof(BuiltInRetroFont).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded font '{ResourceName}' is missing.");

        // PSF1: 4-byte header, then 16 bytes per glyph. The first 256 glyphs keep ASCII at its own code points.
        byte[] header = new byte[Psf1HeaderBytes];
        stream.ReadExactly(header);
        byte[] glyphs = new byte[256 * GlyphBytes];
        stream.ReadExactly(glyphs);
        return new RasterGlyphFont(
            "spleen-8x16", "Spleen 8×16", "PC Screen Font (PSF1)", "spleen-8x16.psfu",
            glyphWidth: 8, glyphHeight: GlyphBytes, glyphCount: 256, glyphs);
    }
}
