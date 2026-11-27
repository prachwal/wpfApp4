using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the Kaypro 10 CP/M 8×16 character ROM (<c>roms/kaypro-10/KAYPRO10.F16</c>, 4096 B = 256×16 B).
/// </summary>
public sealed class Kaypro10RomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int ExpectedByteLength = 256 * 16;

    protected override bool IsExternalRom => true;

    public override string Id => "kaypro10-8x16";

    public override string Name => "Kaypro 10 CP/M 8×16 (KAYPRO10.F16)";

    public override string SourceFormat => "Kaypro 10 ROM (4096 B, 8×16)";

    public override string AssetFileName => Path.Combine("kaypro-10", "KAYPRO10.F16");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected {ExpectedByteLength} bytes for Kaypro 10 .F16 ROM, got {rawBytes.Length}.");
        }

        byte[] unified = GC.AllocateUninitializedArray<byte>(ExpectedByteLength);
        rawBytes[..ExpectedByteLength].CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, "KAYPRO10.F16", glyphWidth: 8, glyphHeight: 16, glyphCount: 256, unified);
    }
}
