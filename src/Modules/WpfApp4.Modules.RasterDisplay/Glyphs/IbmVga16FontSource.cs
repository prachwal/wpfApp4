using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the IBM PC VGA BIOS 8×16 raw binary font (<c>ibm_vga_8x16.f16</c>, 4096 bytes, CP437).
/// </summary>
public sealed class IbmVga16FontSource(string? fontsDirectoryOverride = null) : GlyphFontSourceBase(fontsDirectoryOverride)
{
    public const int ExpectedByteLength = 256 * 16;

    public override string Id => "ibm-vga-8x16";

    public override string Name => "IBM VGA BIOS 8×16 (.F16)";

    public override string SourceFormat => "Raw VGA BIOS 8×16 (4096 B, CP437)";

    public override string AssetFileName => "ibm_vga_8x16.f16";

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected at least {ExpectedByteLength} bytes for VGA .F16 font, got {rawBytes.Length}.");
        }

        byte[] unified = GC.AllocateUninitializedArray<byte>(ExpectedByteLength);
        rawBytes[..ExpectedByteLength].CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, AssetFileName, glyphWidth: 8, glyphHeight: 16, glyphCount: 256, unified);
    }
}
