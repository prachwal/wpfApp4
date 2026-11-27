using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the Commodore 64 lowercase/uppercase PETSCII character ROM (<c>c64_lower.64c</c>, 2050 bytes:
/// 2-byte $3800 PRG load address + 256×8 PETSCII screen codes) and transforms C64 screen-code indices
/// into unified ASCII code points (0..255).
/// </summary>
public sealed class Commodore64LowerFontSource(string? fontsDirectoryOverride = null) : GlyphFontSourceBase(fontsDirectoryOverride)
{
    private const int RawGlyphBytes = 256 * 8;
    private const int PrgHeaderBytes = 2;

    public override string Id => "c64-petscii-8x8";

    public override string Name => "Commodore 64 PETSCII 8×8 (.64C)";

    public override string SourceFormat => "C64 Chargen ROM (.64C PRG + PETSCII→ASCII remap)";

    public override string AssetFileName => "c64_lower.64c";

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        int offset = rawBytes.Length == RawGlyphBytes + PrgHeaderBytes ? PrgHeaderBytes : 0;
        if (rawBytes.Length < offset + RawGlyphBytes)
        {
            throw new InvalidDataException($"Expected 2048 or 2050 bytes for C64 .64C font, got {rawBytes.Length}.");
        }

        ReadOnlySpan<byte> rom = rawBytes.Slice(offset, RawGlyphBytes);
        byte[] unified = new byte[RawGlyphBytes];

        // Start by copying raw screen codes so block/graphics symbols remain accessible
        rom.CopyTo(unified);

        // Remap standard printable ASCII (0x20..0x7E) from C64 lowercase/uppercase screen-code table
        for (int ascii = 0x20; ascii <= 0x7E; ascii++)
        {
            int screenCode = MapAsciiToC64LowerScreenCode(ascii);
            rom.Slice(screenCode * 8, 8).CopyTo(unified.AsSpan(ascii * 8, 8));
        }

        return new RasterGlyphFont(Id, Name, SourceFormat, AssetFileName, glyphWidth: 8, glyphHeight: 8, glyphCount: 256, unified);
    }

    internal static int MapAsciiToC64LowerScreenCode(int ascii) => ascii switch
    {
        '@' => 0,
        >= 'a' and <= 'z' => ascii - 'a' + 1,      // Screen codes 1..26 = lowercase a..z
        '[' => 27,
        ']' => 29,
        '^' => 30,                                 // Up arrow
        '_' => 100,                                // Underscore/bottom line
        >= ' ' and <= '?' => ascii,                // 32..63 match directly (space, digits, punctuation)
        >= 'A' and <= 'Z' => ascii,                // Screen codes 65..90 = uppercase A..Z
        '|' => 93,                                 // Vertical bar
        '~' => 113,
        _ => 32                                    // Space fallback
    };
}
