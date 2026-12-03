using WpfApp4.Modules.Terminal.Services;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Terminal;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Modules.Terminal.Tests;

public sealed class TerminalScreenRendererTests
{
    /// <summary>A real screen snapshot, made by the VT100 library from the given host bytes.</summary>
    private static ScreenSnapshot Snapshot(int columns, string hostText)
    {
        var terminal = new Vt100Terminal(TerminalSettings.FactoryDefaults with { Columns = columns });
        terminal.Feed(System.Text.Encoding.ASCII.GetBytes(hostText));
        var snapshot = new ScreenSnapshot();
        terminal.CopyTo(snapshot);
        return snapshot;
    }

    [Fact]
    public void Frame_HasTheSizeOfTheScreenInPixels()
    {
        var renderer = new TerminalScreenRenderer(Fonts.Synthetic());

        renderer.Render(Snapshot(132, string.Empty), reverseScreen: false);

        renderer.FrameWidth.Should().Be(1320);
        renderer.FrameHeight.Should().Be(240);
        renderer.Frame.Length.Should().Be(1320 * 240);
    }

    [Fact]
    public void DecSpecialGraphics_UsesTheRomIndexOfTheSameLetter()
    {
        // 23-018E2 keeps the special graphics at index code - 0x5F (0x60 diamond is at 0x01).
        TerminalScreenRenderer.GlyphCode(new Cell(0x60, CharSet.DecSpecialGraphics, CellAttributes.None)).Should().Be(0x01);
        TerminalScreenRenderer.GlyphCode(new Cell(0x7E, CharSet.DecSpecialGraphics, CellAttributes.None)).Should().Be(0x1F);
    }

    [Fact]
    public void AsciiCell_UsesItsOwnCode()
    {
        TerminalScreenRenderer.GlyphCode(new Cell((byte)'A', CharSet.UsAscii, CellAttributes.None)).Should().Be((byte)'A');
    }

    [Fact]
    public void Render_PaintsForegroundPixelsOfAGlyph()
    {
        var bitmap = new byte[256 * 10 * 2];
        // Glyph 'A' (65), row 0: all ten pixels set (first byte full, second byte's top two bits).
        bitmap[65 * 20] = 0xFF;
        bitmap[65 * 20 + 1] = 0xC0;
        var font = new RasterGlyphFont("t", "t", "t", "t.bin", 10, 10, 256, bitmap);
        var renderer = new TerminalScreenRenderer(font);

        renderer.Render(Snapshot(80, "A"), reverseScreen: false);

        renderer.Frame[0].Should().Be(TerminalScreenRenderer.Foreground);
        renderer.Frame[9].Should().Be(TerminalScreenRenderer.Foreground);
    }

    [Fact]
    public void Render_ReverseScreenSwapsColours()
    {
        var renderer = new TerminalScreenRenderer(Fonts.Synthetic());

        renderer.Render(Snapshot(80, string.Empty), reverseScreen: true);

        renderer.Frame[0].Should().Be(TerminalScreenRenderer.Foreground);
    }
}
