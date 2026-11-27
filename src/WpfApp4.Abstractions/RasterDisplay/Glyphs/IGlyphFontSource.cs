namespace WpfApp4.RasterDisplay.Glyphs;

/// <summary>
/// Dedicated binary glyph font loader: one implementation class per binary font file,
/// responsible for reading its binary layout and transforming glyphs into a unified <see cref="RasterGlyphFont"/>.
/// </summary>
public interface IGlyphFontSource
{
    string Id { get; }

    string Name { get; }

    string SourceFormat { get; }

    string AssetFileName { get; }

    RasterGlyphFont Load();
}
