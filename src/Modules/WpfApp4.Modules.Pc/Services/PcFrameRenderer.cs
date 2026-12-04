using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Draws the IBM PC picture into a 640-wide buffer (400 lines; 400 or 480 for the MCGA): text cells with the built-in 8x16 font, or the graphics raster
/// (CGA/EGA colour indices, Hercules pixels) stretched to the frame. Buffers are allocated once; a frame allocates nothing.
/// </summary>
// perf-todo: not yet measured against a Release baseline; the per-pixel loops are plain, the next step is row copies for the text.
internal sealed class PcFrameRenderer
{
    private const int Columns = 80;
    private const int Rows = 25;
    private const int CellCount = Columns * Rows;
    // Hercules 720x348; VGA do 640x480 (karta zgłasza do 600 linii, szerokość do 720).
    private const int MaxGraphicsCount = 720 * 600;
    private const int Width = PcEmulatorSession.ScreenWidth;
    private const int Height = PcEmulatorSession.ScreenHeight;
    private const uint Background = 0xFF000000;
    private const uint MonochromeNormal = 0xFF2BD96A;
    private const uint MonochromeBright = 0xFF9CFFB8;

    // The 16 RGBI colours of the CGA (IBM 5153) and, with the default palette, of the EGA.
    private static readonly uint[] Palette =
    [
        0xFF000000, 0xFF0000AA, 0xFF00AA00, 0xFF00AAAA, 0xFFAA0000, 0xFFAA00AA, 0xFFAA5500, 0xFFAAAAAA,
        0xFF555555, 0xFF5555FF, 0xFF55FF55, 0xFF55FFFF, 0xFFFF5555, 0xFFFF55FF, 0xFFFFFF55, 0xFFFFFFFF,
    ];

    private readonly RasterGlyphFont _font;
    private readonly byte[] _cells = new byte[CellCount];
    private readonly ushort[] _attributes = new ushort[CellCount];
    private readonly byte[] _graphics = new byte[MaxGraphicsCount];
    private readonly int[] _columnSource = new int[Width];
    private readonly uint[] _dacPalette = new uint[256];

    public PcFrameRenderer(RasterGlyphFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (font.GlyphWidth != 8 || font.GlyphHeight != 16)
        {
            throw new ArgumentException("The PC text frame needs an 8x16 font.", nameof(font));
        }

        _font = font;
    }

    /// <summary>
    /// Draws the picture of <paramref name="video"/>: graphics when the adapter is in a graphics mode, else text. The buffer is 640 wide; its height is
    /// 400 lines, or the picture height of an adapter that has one (<see cref="IPcPictureGeometry"/>: the MCGA, 400 or 480 lines).
    /// </summary>
    public void Render(IDevice video, bool monochrome, Span<uint> bgra)
    {
        if (video is IPcGraphicsDisplay { IsGraphics: true } graphics)
        {
            RenderGraphics(graphics, monochrome, bgra);
            return;
        }

        if (video is IPcMachineDisplay text)
        {
            _ = text.CopyFrameTo(_cells, _attributes);
            RenderText(monochrome, text as McgaAdapter, bgra);
            if (bgra.Length > Width * Height)
            {
                // Lines below the 25 text rows (a 480-line picture in a text mode) stay dark.
                bgra[(Width * Height)..].Fill(Background);
            }

            return;
        }

        bgra.Fill(Background);
    }

    /// <summary>The text on screen, one line per row, trailing blanks removed (what the MCP reads as <c>screenText</c>).</summary>
    public string ReadText(IDevice video)
    {
        if (video is not IPcMachineDisplay text || video is IPcGraphicsDisplay { IsGraphics: true })
        {
            return string.Empty;
        }

        _ = text.CopyFrameTo(_cells, _attributes);
        System.Text.StringBuilder builder = new(CellCount + Rows);
        for (int row = 0; row < Rows; row++)
        {
            int start = builder.Length;
            for (int column = 0; column < Columns; column++)
            {
                _ = builder.Append((char)_cells[(row * Columns) + column]);
            }

            int end = builder.Length;
            while (end > start && builder[end - 1] == ' ')
            {
                end--;
            }

            builder.Length = end;
            if (row < Rows - 1)
            {
                _ = builder.Append('\n');
            }
        }

        return builder.ToString();
    }

    // MCGA text (TR 1-40): the attribute nibbles are palette addresses, so the colours come from the DAC; EGA/CGA/VGA text keeps the fixed RGBI colours.
    private void RenderText(bool monochrome, McgaAdapter? mcga, Span<uint> bgra)
    {
        int glyphHeight = _font.GlyphHeight;
        bool dacColours = mcga is not null && !monochrome;
        if (dacColours)
        {
            mcga!.CopyDacPaletteTo(_dacPalette);
        }

        for (int cell = 0; cell < CellCount; cell++)
        {
            byte attribute = (byte)_attributes[cell];
            uint foreground;
            uint background;
            if (monochrome)
            {
                // MDA/Hercules: bit 3 is brightness, 0x70 is reverse video.
                bool bright = (attribute & 0x08) != 0;
                bool reverse = (attribute & 0x77) == 0x70;
                foreground = reverse ? Background : bright ? MonochromeBright : MonochromeNormal;
                background = reverse ? MonochromeNormal : Background;
            }
            else if (dacColours)
            {
                foreground = _dacPalette[attribute & 0x0F];
                background = _dacPalette[(attribute >> 4) & 0x0F];
            }
            else
            {
                // CGA/EGA: low nibble is the text colour, bits 4-6 the background, bit 7 blink (not drawn).
                foreground = Palette[attribute & 0x0F];
                background = Palette[(attribute >> 4) & 0x07];
            }

            ReadOnlySpan<byte> glyph = _font.GetGlyphRows(_cells[cell]);
            int left = (cell % Columns) * 8;
            int top = (cell / Columns) * glyphHeight;
            for (int y = 0; y < glyphHeight; y++)
            {
                byte rowBits = glyph[y];
                int offset = ((top + y) * Width) + left;
                for (int x = 0; x < 8; x++)
                {
                    bgra[offset + x] = (rowBits & (0x80 >> x)) != 0 ? foreground : background;
                }
            }
        }
    }

    private void RenderGraphics(IPcGraphicsDisplay display, bool monochrome, Span<uint> bgra)
    {
        int sourceWidth = display.RasterWidth;
        int sourceHeight = display.RasterHeight;
        int count = sourceWidth * sourceHeight;
        if (sourceWidth <= 0 || sourceHeight <= 0 || count > _graphics.Length)
        {
            bgra.Fill(Background);
            return;
        }

        _ = display.CopyGraphicsFrameTo(_graphics.AsSpan(0, count));
        // VGA: indeksy są wpisami 256-kolorowego DAC (paleta z karty); EGA/CGA: 16 kolorów RGBI.
        bool dac = display is IPcDacDisplay;
        if (display is IPcDacDisplay dacDisplay)
        {
            dacDisplay.CopyDacPaletteTo(_dacPalette);
        }

        // MCGA: the picture has the size of the monitor timing, and the raster is shown 1:1 in whole multiples (320 -> 640 wide, 200 -> 400 lines
        // doubled as the double-scanned modes are; 640x480 as it is). Parts of the picture the raster does not cover stay dark.
        int pictureHeight = bgra.Length / Width;
        bool geometry = display is IPcPictureGeometry;
        int xScale = geometry ? Math.Max(1, Width / sourceWidth) : 1;
        int yScale = geometry ? Math.Max(1, pictureHeight / sourceHeight) : 1;
        for (int x = 0; x < Width; x++)
        {
            _columnSource[x] = geometry ? (x / xScale < sourceWidth ? x / xScale : -1) : x * sourceWidth / Width;
        }

        for (int y = 0; y < pictureHeight; y++)
        {
            int row = geometry ? y / yScale : y * sourceHeight / pictureHeight;
            int sourceRow = row * sourceWidth;
            int target = y * Width;
            if (row >= sourceHeight)
            {
                bgra.Slice(target, Width).Fill(Background);
                continue;
            }

            for (int x = 0; x < Width; x++)
            {
                int column = _columnSource[x];
                if (column < 0)
                {
                    bgra[target + x] = Background;
                    continue;
                }

                byte index = _graphics[sourceRow + column];
                bgra[target + x] = monochrome
                    ? (index == 0 ? Background : MonochromeBright)
                    : dac ? _dacPalette[index] : Palette[index & 0x0F];
            }
        }
    }
}
