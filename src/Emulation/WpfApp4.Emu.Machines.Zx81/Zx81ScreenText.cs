using System.Text;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// Reads the ZX81 picture back as text: every 8×8 cell of the frame is matched against the ROM's
/// own character generator (the 64-glyph table at 0x1E00 the ROM points I at), so characters come
/// from the hardware's font. Both video polarities are accepted.
/// </summary>
public static class Zx81ScreenText
{
    public const int Columns = Zx81Display.Width / 8;
    public const int Rows = Zx81Display.Height / 8;

    /// <summary>The page the ROM loads into I: 64 glyphs × 8 rows.</summary>
    public const int FontPage = 0x1E00;

    private const int GlyphCount = 64;

    public static string Read(ReadOnlySpan<uint> frame, ReadOnlySpan<byte> rom) =>
        string.Join('\n', Decode(frame, rom));

    public static string[] Decode(ReadOnlySpan<uint> frame, ReadOnlySpan<byte> rom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frame.Length, Zx81Display.Width * Zx81Display.Height);
        ArgumentOutOfRangeException.ThrowIfLessThan(rom.Length, FontPage + (GlyphCount * 8));

        var lines = new string[Rows];
        var line = new StringBuilder(Columns);
        for (int row = 0; row < Rows; row++)
        {
            line.Clear();
            for (int col = 0; col < Columns; col++)
            {
                line.Append(ToText(MatchCell(frame, rom, row, col)));
            }

            lines[row] = line.ToString().TrimEnd();
        }

        return lines;
    }

    /// <summary>The D_FILE system variable (pointer to the first display line).</summary>
    public const ushort DisplayFilePointer = 0x400C;

    /// <summary>Characters per display line and bytes per line in the display file (32 cells plus
    /// the 0x76 end marker). Measured: the report "0/0" of a LISTed screen lands at byte 43 of the
    /// display file, which is line 1 (33) plus column 10.</summary>
    public const int CellsPerLine = 32;

    /// <summary>Bytes one display line occupies in the display file.</summary>
    public const int LineStride = 33;

    /// <summary>
    /// Reads the screen from the machine's display file instead of its pixels: the ROM stores the
    /// picture there as one character per byte, keywords already expanded to letters (measured on
    /// the real ROM — a LISTed line holds "PRINT" as five characters, not a token), so this is what
    /// the machine believes is on screen.
    /// </summary>
    public static string ReadDisplayFile(Zx81Bus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);

        ushort address = (ushort)(bus.Read(DisplayFilePointer) | (bus.Read((ushort)(DisplayFilePointer + 1)) << 8));
        var lines = new string[Rows];
        var line = new StringBuilder(Columns);
        for (int row = 0; row < Rows; row++)
        {
            line.Clear();
            ushort lineStart = (ushort)(address + (row * LineStride));
            for (int column = 0; column < CellsPerLine; column++)
            {
                byte value = bus.Read((ushort)(lineStart + column));
                // 0x76 is the ZX81's empty cell as well as its end marker: both show as nothing.
                if (value == 0x76)
                {
                    continue;
                }

                line.Append(ToText(value & 0x3F));
            }

            lines[row] = line.ToString().TrimEnd();
        }

        return string.Join('\n', lines);
    }

    /// <summary>The glyph index (0-63) a cell shows, or null for a blank/unknown cell.</summary>
    public static int? MatchCell(ReadOnlySpan<uint> frame, ReadOnlySpan<byte> rom, int row, int col)
    {
        Span<byte> bits = stackalloc byte[8];
        bool any = false;
        for (int y = 0; y < 8; y++)
        {
            int pixelRow = (row * 8) + y;
            byte rowBits = 0;
            for (int x = 0; x < 8; x++)
            {
                uint pixel = frame[(pixelRow * Zx81Display.Width) + (col * 8) + x];
                if ((pixel & 0x00FFFFFF) != 0)
                {
                    rowBits |= (byte)(0x80 >> x);
                    any = true;
                }
            }

            bits[y] = rowBits;
        }

        if (!any)
        {
            return null;
        }

        for (int code = 0; code < GlyphCount; code++)
        {
            ReadOnlySpan<byte> glyph = rom.Slice(FontPage + (code * 8), 8);
            bool same = true;
            bool inverse = true;
            for (int i = 0; i < 8; i++)
            {
                same &= bits[i] == glyph[i];
                inverse &= bits[i] == (byte)~glyph[i];
            }

            if (same || inverse)
            {
                return code;
            }
        }

        return null;
    }

    /// <summary>Maps a glyph index through the ZX81 character set (read off a dump of the ROM's
    /// font): 0x1C-0x25 are the digits, 0x26-0x3F the letters, 0x10-0x1B the punctuation.</summary>
    public static string ToText(int? glyph) => glyph switch
    {
        null or 0x00 => " ",
        0x0B => "\"",
        0x0C => "£",
        0x0E => ":",
        0x0F => "?",
        0x10 => "(",
        0x11 => ")",
        0x12 => ">",
        0x13 => "<",
        0x14 => "=",
        0x15 => "+",
        0x16 => "-",
        0x17 => "*",
        0x18 => "/",
        0x19 => ";",
        0x1A => ",",
        0x1B => ".",
        >= 0x1C and <= 0x25 => ((char)('0' + (glyph.Value - 0x1C))).ToString(),
        >= 0x26 and <= 0x3F => ((char)('A' + (glyph.Value - 0x26))).ToString(),
        _ => " ",
    };
}
