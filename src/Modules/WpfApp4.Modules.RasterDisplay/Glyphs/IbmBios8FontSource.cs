using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the IBM PC BIOS 8×8 raw binary font (<c>ibm_bios_8x8.f08</c>, 2048 bytes, CP437).
/// </summary>
public sealed class IbmBios8FontSource(string? fontsDirectoryOverride = null) : GlyphFontSourceBase(fontsDirectoryOverride)
{
    public const int ExpectedByteLength = 256 * 8;

    public override string Id => "ibm-bios-8x8";

    public override string Name => "IBM PC BIOS 8×8 (.F08)";

    public override string SourceFormat => "Raw IBM BIOS 8×8 (2048 B, CP437)";

    public override string AssetFileName => "ibm_bios_8x8.f08";

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected at least {ExpectedByteLength} bytes for IBM .F08 font, got {rawBytes.Length}.");
        }

        byte[] unified = GC.AllocateUninitializedArray<byte>(ExpectedByteLength);
        rawBytes[..ExpectedByteLength].CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, AssetFileName, glyphWidth: 8, glyphHeight: 8, glyphCount: 256, unified);
    }
}
