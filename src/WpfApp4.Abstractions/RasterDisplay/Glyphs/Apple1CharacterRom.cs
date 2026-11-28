using System.IO;

namespace WpfApp4.RasterDisplay.Glyphs;

/// <summary>
/// Decoder of the Apple I Signetics 2513 dump (1024 B = 128 characters x 8 rows). The dump stores the leftmost
/// of its five dots in bit 1; the result is MSB-first 7x8 cells, with lowercase folded to uppercase as the
/// real machine, which has no lowercase, would show it.
/// </summary>
public static class Apple1CharacterRom
{
    public const int Length = 1024;

    public static RasterGlyphFont Parse(
        ReadOnlySpan<byte> rom,
        string id = "apple1-2513-7x8",
        string name = "Apple I Signetics 2513 7×8",
        string sourceFormat = "Signetics 2513 ROM (1024 B, mirrored 7×8 uppercase)")
    {
        if (rom.Length < Length)
        {
            throw new InvalidDataException($"Expected {Length} bytes for Apple I 2513 ROM, got {rom.Length}.");
        }

        byte[] cells = new byte[256 * 8];
        for (int code = 0; code < 256; code++)
        {
            int ascii = code & 0x7F;
            if (ascii >= 0x60)
            {
                ascii -= 0x20;
            }

            for (int row = 0; row < 8; row++)
            {
                cells[(code * 8) + row] = MirrorToCell(rom[(ascii * 8) + row]);
            }
        }

        return new RasterGlyphFont(id, name, sourceFormat, "apple1-2513.bin", glyphWidth: 7, glyphHeight: 8, glyphCount: 256, cells);
    }

    private static byte MirrorToCell(byte row)
    {
        int cell = 0;
        for (int bit = 1; bit <= 5; bit++)
        {
            if ((row & (1 << bit)) != 0)
            {
                cell |= 1 << (8 - bit);
            }
        }

        return (byte)cell;
    }
}
