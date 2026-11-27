using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the authentic Amstrad CPC 464/6128 8×8 character matrix embedded at offset 0x3800..0x3FFF
/// inside the OS ROM (<c>roms/amstrad-cpc/cpc464.rom</c>, 32768 B → 256×8 B).
/// </summary>
public sealed class AmstradCpcRomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int FontTableOffset = 0x3800;
    public const int FontTableLength = 256 * 8;
    public const int MinRomLength = FontTableOffset + FontTableLength;

    protected override bool IsExternalRom => true;

    public override string Id => "amstrad-cpc-8x8";

    public override string Name => "Amstrad CPC 464/6128 8×8 (cpc464.rom)";

    public override string SourceFormat => "Amstrad CPC OS ROM (0x3800..0x3FFF, 8×8)";

    public override string AssetFileName => Path.Combine("amstrad-cpc", "cpc464.rom");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < MinRomLength)
        {
            throw new InvalidDataException($"Expected at least {MinRomLength} bytes for Amstrad CPC ROM, got {rawBytes.Length}.");
        }

        byte[] unified = GC.AllocateUninitializedArray<byte>(FontTableLength);
        rawBytes.Slice(FontTableOffset, FontTableLength).CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, "cpc464.rom", glyphWidth: 8, glyphHeight: 8, glyphCount: 256, unified);
    }
}
