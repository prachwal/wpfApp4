using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the authentic DEC VT100 character ROM (<c>roms/dec-vt100/23-018E2.bin</c>, 2048 B = 128×16 B)
/// and transforms it using the VT100 dot-stretcher into unified 10×10 monochrome glyphs.
/// </summary>
public sealed class DecVt100RomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int ExpectedByteLength = 2048;
    private const int CellWidth = 10;
    private const int CellHeight = 10;
    private const int BytesPerRow = 2;

    protected override bool IsExternalRom => true;

    public override string Id => "dec-vt100-10x10";

    public override string Name => "DEC VT100 10×10 (23-018E2.bin)";

    public override string SourceFormat => "DEC VT100 ROM (2048 B, dot-stretched 10×10)";

    public override string AssetFileName => Path.Combine("dec-vt100", "23-018E2.bin");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < ExpectedByteLength)
        {
            throw new InvalidDataException($"Expected {ExpectedByteLength} bytes for DEC VT100 ROM, got {rawBytes.Length}.");
        }

        byte[] unified = new byte[256 * CellHeight * BytesPerRow];

        for (int code = 0; code < 128; code++)
        {
            for (int row = 0; row < CellHeight; row++)
            {
                // VT100 hardware maps row 0 to ROM byte 15, rows 1..9 to ROM bytes 0..8
                int romScan = row == 0 ? 15 : row - 1;
                byte dots = rawBytes[code * 16 + romScan];
                int rowOffset = (code * CellHeight + row) * BytesPerRow;

                for (int col = 0; col < 8; col++)
                {
                    if ((dots & (0x80 >> col)) == 0)
                    {
                        continue;
                    }

                    SetPixel(unified, rowOffset, col);
                    SetPixel(unified, rowOffset, col + 1);
                    if (col == 7)
                    {
                        SetPixel(unified, rowOffset, col + 2);
                    }
                }
            }
        }

        return new RasterGlyphFont(Id, Name, SourceFormat, "23-018E2.bin", CellWidth, CellHeight, glyphCount: 256, unified);
    }

    private static void SetPixel(byte[] bits, int rowOffset, int x) =>
        bits[rowOffset + (x >> 3)] |= (byte)(0x80 >> (x & 7));
}
