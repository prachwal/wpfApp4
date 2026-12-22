using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Draws the IBM PC picture into a 640-wide buffer (400 lines; the MCGA 400 or 480, the VGA its displayed lines in graphics): text cells with the built-in
/// 8x16 font, or the graphics raster (CGA/EGA colour indices, Hercules pixels) stretched to the frame. Two steps: <see cref="Capture"/> copies the adapter
/// state under the emulation lock, <see cref="Draw"/> draws it without the lock. Buffers are allocated once; a frame allocates nothing.
/// Not thread-safe by itself: the session keeps Capture and Draw apart with its render lock.
/// </summary>
// perf-reviewed 2026-12-05: split into Capture (under the emulation lock) and Draw (outside it); VGA Render per frame unchanged (Release, best of 5x200,
// PcVgaPerformanceBenchmarkTests (a)): text 0.31 -> 0.31 ms, 13h 0.51 -> 0.53 ms, 12h 1.34 -> 1.43 ms (now 480 rows, was 400), 10h 1.07 -> 1.04 ms; 0 B/frame.
// Capture is the CopyGraphicsFrameTo share (12h 1.0 ms, 13h 0.16 ms); the rest runs without the lock.
// perf-todo: text cells are drawn pixel by pixel; row copies of pre-expanded glyph rows are the next step if text drawing shows up.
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
    private static readonly uint[] EgaPalette = CreateEgaPalette();

    private static uint[] CreateEgaPalette()
    {
        var colors = new uint[64];
        for (var code = 0; code < colors.Length; code++)
        {
            var red = ((code >> 2) & 1) * 0xAA + ((code >> 5) & 1) * 0x55;
            var green = ((code >> 1) & 1) * 0xAA + ((code >> 4) & 1) * 0x55;
            var blue = (code & 1) * 0xAA + ((code >> 3) & 1) * 0x55;
            colors[code] = 0xFF000000u | ((uint)red << 16) | ((uint)green << 8) | (uint)blue;
        }
        return colors;
    }

    private readonly RasterGlyphFont _font;
    private readonly byte[] _cells = new byte[CellCount];
    private readonly ushort[] _attributes = new ushort[CellCount];
    private readonly byte[] _graphics = new byte[MaxGraphicsCount];
    private readonly int[] _columnSource = new int[Width];
    private readonly uint[] _dacPalette = new uint[256];
    private readonly byte[] _readCells = new byte[CellCount];
    private readonly ushort[] _readAttributes = new ushort[CellCount];

    // The snapshot taken by Capture.
    private enum SnapshotKind { Blank, Text, Graphics }

    private SnapshotKind _kind;
    private bool _monochrome;
    private bool _dacColours;
    private bool _egaColours;
    private bool _geometry;
    private int _sourceWidth;
    private int _sourceHeight;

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
    /// 400 lines, or the picture height of an adapter that has one (<see cref="IPcPictureGeometry"/>: MCGA 400 or 480, VGA 350 to 600 in graphics).
    /// <see cref="Capture"/> followed by <see cref="Draw"/>.
    /// </summary>
    public void Render(IDevice? video, bool monochrome, Span<uint> bgra)
    {
        Capture(video, monochrome, version: 0);
        Draw(bgra);
    }

    /// <summary>Version of the machine the snapshot was taken at; <see cref="long.MinValue"/> until the first <see cref="Capture"/>.</summary>
    public long SnapshotVersion { get; private set; } = long.MinValue;

    /// <summary>Lines of the picture the snapshot was taken for: 400, or the <see cref="IPcPictureGeometry.PictureHeight"/> of the adapter.</summary>
    public int SnapshotHeight { get; private set; } = Height;

    /// <summary>
    /// Copies everything <see cref="Draw"/> needs from the adapter (text cells and attributes, or the graphics indices, the DAC palette and the
    /// mode flags) into the buffers of this renderer. Called under the emulation lock; <see cref="Draw"/> then runs without it and never
    /// touches the adapter, so the machine may run, be rebuilt or be disposed meanwhile. Allocates nothing.
    /// </summary>
    public void Capture(IDevice? video, bool monochrome, long version)
    {
        _monochrome = monochrome;
        SnapshotVersion = version;
        SnapshotHeight = video is IPcPictureGeometry picture ? picture.PictureHeight : Height;
        _geometry = video is IPcPictureGeometry;
        if (video is IPcGraphicsDisplay { IsGraphics: true } graphics)
        {
            _sourceWidth = graphics.RasterWidth;
            _sourceHeight = graphics.RasterHeight;
            int count = _sourceWidth * _sourceHeight;
            if (_sourceWidth <= 0 || _sourceHeight <= 0 || count > _graphics.Length)
            {
                _kind = SnapshotKind.Blank;
                return;
            }

            _kind = SnapshotKind.Graphics;
            _ = graphics.CopyGraphicsFrameTo(_graphics.AsSpan(0, count));
            // EGA zwraca kody rgbRGB, VGA indeksy DAC, CGA indeksy RGBI.
            _dacColours = graphics is IPcDacDisplay;
            _egaColours = graphics is EgaAdapter && !_dacColours;
            if (graphics is IPcDacDisplay dacDisplay)
            {
                dacDisplay.CopyDacPaletteTo(_dacPalette);
            }

            return;
        }

        if (video is IPcMachineDisplay text)
        {
            _kind = SnapshotKind.Text;
            _ = text.CopyFrameTo(_cells, _attributes);
            // MCGA text (TR 1-40): the attribute nibbles are palette addresses, so the colours come from the DAC.
            _dacColours = video is McgaAdapter && !monochrome;
            if (_dacColours)
            {
                ((McgaAdapter)video).CopyDacPaletteTo(_dacPalette);
            }

            return;
        }

        _kind = SnapshotKind.Blank;
    }

    /// <summary>Draws the last <see cref="Capture"/> into <paramref name="bgra"/> (640 wide; its length gives the picture height).</summary>
    public void Draw(Span<uint> bgra)
    {
        switch (_kind)
        {
            case SnapshotKind.Graphics:
                RenderGraphics(bgra);
                break;
            case SnapshotKind.Text:
                RenderText(bgra);
                if (bgra.Length > Width * Height)
                {
                    // Lines below the 25 text rows (a 480-line picture in a text mode) stay dark.
                    bgra[(Width * Height)..].Fill(Background);
                }

                break;
            default:
                bgra.Fill(Background);
                break;
        }
    }

    /// <summary>The text on screen, one line per row, trailing blanks removed (what the MCP reads as <c>screenText</c>).</summary>
    public string ReadText(IDevice video)
    {
        if (video is not IPcMachineDisplay text || video is IPcGraphicsDisplay { IsGraphics: true })
        {
            return string.Empty;
        }

        // Own buffers: Draw may be reading the snapshot on another thread.
        _ = text.CopyFrameTo(_readCells, _readAttributes);
        System.Text.StringBuilder builder = new(CellCount + Rows);
        for (int row = 0; row < Rows; row++)
        {
            int start = builder.Length;
            for (int column = 0; column < Columns; column++)
            {
                _ = builder.Append((char)_readCells[(row * Columns) + column]);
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
    private void RenderText(Span<uint> bgra)
    {
        int glyphHeight = _font.GlyphHeight;
        bool monochrome = _monochrome;
        bool dacColours = _dacColours;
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

    // perf-reviewed 2026-12-20: EGA 100 klatek Release, 320x200 72,85 -> 52,75 ms,
    // 640x200 85,77 -> 65,55 ms, 640x350 105,04 -> 85,14 ms; 0 B w obu wersjach.
    private void RenderGraphics(Span<uint> bgra)
    {
        int sourceWidth = _sourceWidth;
        int sourceHeight = _sourceHeight;
        bool monochrome = _monochrome;
        bool dac = _dacColours;
        uint[] palette = _egaColours ? EgaPalette : Palette;
        int paletteMask = _egaColours ? 0x3F : 0x0F;

        // MCGA/VGA: the picture has the size of the monitor timing, and the raster is shown 1:1 in whole multiples (320 -> 640 wide, 200 -> 400 lines
        // doubled as the double-scanned modes are; 640x480 and 640x350 as they are). Parts of the picture the raster does not cover stay dark.
        // A width that does not divide 640 (VGA 360 or 720 dots) is scaled to the full width.
        int pictureHeight = bgra.Length / Width;
        bool geometry = _geometry;
        bool wholeColumns = geometry && Width % sourceWidth == 0;
        int xScale = wholeColumns ? Width / sourceWidth : 1;
        int yScale = geometry ? Math.Max(1, pictureHeight / sourceHeight) : 1;
        for (int x = 0; x < Width; x++)
        {
            _columnSource[x] = wholeColumns ? x / xScale : x * sourceWidth / Width;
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
                    : dac ? _dacPalette[index] : palette[index & paletteMask];
            }
        }
    }
}
