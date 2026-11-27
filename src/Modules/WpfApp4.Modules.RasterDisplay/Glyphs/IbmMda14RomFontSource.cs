using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the IBM MDA / Hercules 8×14 character ROM (<c>roms/ibm-mda/MDA9.F14</c>, 3584 B = 256×14 B).
/// </summary>
public sealed class IbmMda14RomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int ExpectedByteLength = 256 * 14;

    protected override bool IsExternalRom => true;

    public override string Id => "ibm-mda-8x14";

    public override string Name => "IBM MDA / Hercules 8×14 (MDA9.F14)";

    public override string SourceFormat => "IBM MDA/Hercules ROM (3584 B, 8×14 CP437)";

    public override string AssetFileName => Path.Combine("ibm-mda", "MDA9.F14");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected {ExpectedByteLength} bytes for IBM MDA .F14 ROM, got {rawBytes.Length}.");
        }

        byte[] unified = GC.AllocateUninitializedArray<byte>(ExpectedByteLength);
        rawBytes[..ExpectedByteLength].CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, "MDA9.F14", glyphWidth: 8, glyphHeight: 14, glyphCount: 256, unified);
    }
}
