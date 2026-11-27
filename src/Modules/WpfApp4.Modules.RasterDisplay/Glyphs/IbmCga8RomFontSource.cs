using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the authentic IBM CGA 8×8 character ROM (<c>roms/ibm-cga/CGA.F08</c>, 2048 B = 256×8 B, CP437).
/// </summary>
public sealed class IbmCga8RomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int ExpectedByteLength = 256 * 8;

    protected override bool IsExternalRom => true;

    public override string Id => "ibm-cga-8x8";

    public override string Name => "IBM CGA 8×8 (CGA.F08)";

    public override string SourceFormat => "IBM CGA ROM (2048 B, 8×8 CP437)";

    public override string AssetFileName => Path.Combine("ibm-cga", "CGA.F08");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected {ExpectedByteLength} bytes for IBM CGA .F08 ROM, got {rawBytes.Length}.");
        }

        byte[] unified = GC.AllocateUninitializedArray<byte>(ExpectedByteLength);
        rawBytes[..ExpectedByteLength].CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, "CGA.F08", glyphWidth: 8, glyphHeight: 8, glyphCount: 256, unified);
    }
}
