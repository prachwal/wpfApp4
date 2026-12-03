using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Terminal.Screen;

namespace WpfApp4.Modules.Terminal.Services;

/// <summary>
/// Draws a VT100 screen with the shared <see cref="TextCellRenderer"/> and the DEC VT100 font from the RasterDisplay
/// glyph sources. The DEC special graphics set is stored in the ROM at index <c>code - 0x5F</c> (checked against
/// 23-018E2: 0x60 is the diamond at index 0x01, 0x7E the middle dot at 0x1F).
/// </summary>
// perf-reviewed 2026-12-03: frame and cell buffers are allocated once per column count; a frame is one pass over the 24 x columns cells through TextCellRenderer, with no allocation per character. UI rate only (about 30 frames a second, only when the screen version changed); not measured.
public sealed class TerminalScreenRenderer
{
    public const uint Foreground = 0xFFD8D8D8u;
    public const uint Background = 0xFF000000u;

    private readonly RasterGlyphFont _font;
    private byte[] _cells = [];
    private uint[] _frame = [];
    private int _columns;

    public TerminalScreenRenderer(RasterGlyphFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        _font = font;
    }

    /// <summary>Pixels of the last rendered frame, row by row, 0xAARRGGBB.</summary>
    public uint[] Frame => _frame;

    public int FrameWidth => _columns * _font.GlyphWidth;

    public int FrameHeight => ScreenSnapshot.Rows * _font.GlyphHeight;

    public void Render(ScreenSnapshot snapshot, bool reverseScreen)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        EnsureBuffers(snapshot.Columns);

        int columns = snapshot.Columns;
        int cursorCell = -1;
        for (var row = 0; row < ScreenSnapshot.Rows; row++)
        {
            int source = row * ScreenSnapshot.MaxColumns;
            int target = row * columns;
            for (var col = 0; col < columns; col++)
            {
                _cells[target + col] = GlyphCode(snapshot.Cells[source + col]);
            }
        }

        if (snapshot.CursorVisible && snapshot.CursorRow < ScreenSnapshot.Rows && snapshot.CursorColumn < columns)
        {
            cursorCell = snapshot.CursorRow * columns + snapshot.CursorColumn;
        }

        uint foreground = reverseScreen ? Background : Foreground;
        uint background = reverseScreen ? Foreground : Background;
        TextCellRenderer.Render(_font, _cells, columns, _frame, foreground, background, cursorCell);
    }

    /// <summary>Glyph index in the DEC font for a cell (the DEC special graphics set is remapped).</summary>
    internal static byte GlyphCode(Cell cell) =>
        cell.Set == CharSet.DecSpecialGraphics && cell.Code is >= 0x5F and <= 0x7E
            ? (byte)(cell.Code - 0x5F)
            : cell.Code;

    private void EnsureBuffers(int columns)
    {
        if (columns == _columns)
        {
            return;
        }

        _columns = columns;
        _cells = new byte[columns * ScreenSnapshot.Rows];
        _frame = new uint[FrameWidth * FrameHeight];
    }
}
