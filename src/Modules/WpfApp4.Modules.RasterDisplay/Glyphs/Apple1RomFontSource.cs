using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the Apple I Signetics 2513 character ROM (<c>roms/apple1/apple1-2513.bin</c>, 1024 B = 128×8 B),
/// mirrors bits 1..5 into 7×8 cells (MSB-left), and folds lowercase ASCII to uppercase as on real Apple I hardware.
/// </summary>
public sealed class Apple1RomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int ExpectedByteLength = 1024;

    protected override bool IsExternalRom => true;

    public override string Id => "apple1-2513-7x8";

    public override string Name => "Apple I Signetics 2513 7×8 (.bin)";

    public override string SourceFormat => "Signetics 2513 ROM (1024 B, mirrored 7×8 uppercase)";

    public override string AssetFileName => Path.Combine("apple1", "apple1-2513.bin");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected {ExpectedByteLength} bytes for Apple I 2513 ROM, got {rawBytes.Length}.");
        }

        byte[] unified = new byte[256 * 8];
        for (int code = 0; code < 256; code++)
        {
            int ascii = code & 0x7F;
            if (ascii >= 0x60)
            {
                ascii -= 0x20;
            }

            for (int row = 0; row < 8; row++)
            {
                unified[code * 8 + row] = MirrorToCell(rawBytes[ascii * 8 + row]);
            }
        }

        return new RasterGlyphFont(Id, Name, SourceFormat, "apple1-2513.bin", glyphWidth: 7, glyphHeight: 8, glyphCount: 256, unified);
    }

    private static byte MirrorToCell(byte rom)
    {
        int cell = 0;
        for (int bit = 1; bit <= 5; bit++)
        {
            if ((rom & (1 << bit)) != 0)
            {
                // Place leftmost glyph dot in bit 7..3 for MSB-first RasterGlyphFont rendering
                cell |= 1 << (8 - bit);
            }
        }

        return (byte)cell;
    }
}
