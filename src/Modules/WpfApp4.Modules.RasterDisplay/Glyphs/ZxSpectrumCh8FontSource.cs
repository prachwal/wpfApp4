using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the ZX Spectrum 8×8 binary font (<c>zx_spectrum_8x8.ch8</c>, 768 bytes = 96 glyphs
/// covering ASCII 0x20..0x7F) and transforms it into the unified 256-glyph ASCII atlas.
/// </summary>
public sealed class ZxSpectrumCh8FontSource(string? fontsDirectoryOverride = null) : GlyphFontSourceBase(fontsDirectoryOverride)
{
    public const int ExpectedByteLength = 96 * 8;
    private const int FirstAsciiCode = 0x20;

    public override string Id => "zx-spectrum-8x8";

    public override string Name => "ZX Spectrum 8×8 (.CH8)";

    public override string SourceFormat => "ZX Spectrum .CH8 (768 B, 96 glyphs 0x20..0x7F)";

    public override string AssetFileName => "zx_spectrum_8x8.ch8";

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected at least {ExpectedByteLength} bytes for ZX Spectrum .CH8 font, got {rawBytes.Length}.");
        }

        byte[] unified = new byte[256 * 8];
        rawBytes[..ExpectedByteLength].CopyTo(unified.AsSpan(FirstAsciiCode * 8, ExpectedByteLength));

        return new RasterGlyphFont(Id, Name, SourceFormat, AssetFileName, glyphWidth: 8, glyphHeight: 8, glyphCount: 256, unified);
    }
}
