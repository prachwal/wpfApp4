using System.Text;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// Reads the ZX80 picture back as text: every 8×8 cell of the frame is matched against the ROM's
/// own character generator (the 512-byte table at 0x0E00 the ROM points I at), so the characters
/// come from the hardware's font rather than from a transcription. Both video polarities are
/// accepted — the ZX80 stores keywords with bit 7 clear, which the ULA renders inverted.
/// </summary>
public static class Zx80ScreenText
{
    public const int Columns = Zx80Display.Width / 8;
    public const int Rows = Zx80Display.Height / 8;

    /// <summary>The page the ROM loads into I at boot: 64 glyphs × 8 rows.</summary>
    public const int FontPage = 0x0E00;

    private const int GlyphCount = 64;

    /// <summary>The screen as lines of text, trailing blanks trimmed.</summary>
    public static string Read(ReadOnlySpan<uint> frame, ReadOnlySpan<byte> rom) =>
        string.Join('\n', Decode(frame, rom));

    /// <summary>The screen as 24 lines of up to 32 characters.</summary>
    public static string[] Decode(ReadOnlySpan<uint> frame, ReadOnlySpan<byte> rom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frame.Length, Zx80Display.Width * Zx80Display.Height);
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

    /// <summary>
    /// Reads the screen from the machine's display file instead of its pixels: the ROM stores the
    /// picture there as one character per byte (keywords already expanded to letters, measured on
    /// the real ROM), so this is what the machine believes is on screen, independent of whether the
    /// raster has repainted yet.
    /// </summary>
    public static string ReadDisplayFile(Zx80Bus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);

        ushort address = (ushort)(bus.Read(DisplayFilePointer) | (bus.Read((ushort)(DisplayFilePointer + 1)) << 8));
        var lines = new List<string>(Rows);
        var line = new StringBuilder(Columns);
        for (int offset = 0; offset < Rows * (Columns + 1) && lines.Count < Rows; offset++)
        {
            byte value = bus.Read((ushort)(address + offset));
            if (value == 0x76)
            {
                lines.Add(line.ToString().TrimEnd());
                line.Clear();
                continue;
            }

            line.Append(ToText(value & 0x3F));
        }

        if (line.Length > 0 && lines.Count < Rows)
        {
            lines.Add(line.ToString().TrimEnd());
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
            int pixelRow = row * 8 + y;
            byte rowBits = 0;
            for (int x = 0; x < 8; x++)
            {
                uint pixel = frame[(pixelRow * Zx80Display.Width) + (col * 8) + x];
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

    /// <summary>Maps a glyph index through the ZX80 character set. The order below is read off a
    /// dump of the ROM's font: 0x1C-0x25 are the digits, 0x26-0x3F the letters, and 0x10-0x1B the
    /// punctuation the ROM draws.</summary>
    public static string ToText(int? glyph) => glyph switch
    {
        null or 0x00 => " ",
        0x01 => "\"",
        0x0C => "£",
        0x0E => ":",
        0x0F => "?",
        0x10 => "(",
        0x11 => ")",
        0x12 => "-",
        0x13 => "+",
        0x14 => "*",
        0x15 => "/",
        0x16 => "=",
        0x17 => ">",
        0x18 => "<",
        0x19 => ";",
        0x1A => ",",
        0x1B => ".",
        >= 0x1C and <= 0x25 => ((char)('0' + (glyph.Value - 0x1C))).ToString(),
        >= 0x26 and <= 0x3F => ((char)('A' + (glyph.Value - 0x26))).ToString(),
        _ => " ",
    };
}
