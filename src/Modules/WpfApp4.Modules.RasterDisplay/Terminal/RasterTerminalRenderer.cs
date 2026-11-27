using System.Globalization;
using System.Runtime.CompilerServices;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Terminal;

public enum TerminalDemoScene
{
    SystemBootBanner = 0,
    GlyphAtlasTable = 1,
    CustomTerminalText = 2
}

public sealed record TerminalColorScheme(
    string Id,
    string Name,
    uint Foreground,
    uint Accent,
    uint Muted,
    uint Background,
    uint Border);

public static class TerminalColorSchemes
{
    public static TerminalColorScheme C64Blue { get; } = new(
        "c64-blue",
        "Commodore 64 Blue",
        Foreground: 0xFFA59BFFu,
        Accent: 0xFFFFFFFFu,
        Muted: 0xFF7C70DAu,
        Background: 0xFF352879u,
        Border: 0xFF6C5EB5u);

    public static TerminalColorScheme VgaDos { get; } = new(
        "vga-dos",
        "IBM VGA DOS",
        Foreground: 0xFFD8D8D8u,
        Accent: 0xFF55FFFFu,
        Muted: 0xFFAAAAAAu,
        Background: 0xFF000000u,
        Border: 0xFF0000AAu);

    public static TerminalColorScheme AmberCrt { get; } = new(
        "amber-crt",
        "Amber Phosphor CRT",
        Foreground: 0xFFFFB000u,
        Accent: 0xFFFFE57Fu,
        Muted: 0xFFB87800u,
        Background: 0xFF140B00u,
        Border: 0xFF281600u);

    public static TerminalColorScheme GreenPhosphor { get; } = new(
        "green-crt",
        "Green Phosphor CRT",
        Foreground: 0xFF33FF66u,
        Accent: 0xFFCCFFE0u,
        Muted: 0xFF189940u,
        Background: 0xFF001408u,
        Border: 0xFF002810u);

    public static TerminalColorScheme ZxSpectrum { get; } = new(
        "zx-spectrum",
        "ZX Spectrum Paper",
        Foreground: 0xFF101010u,
        Accent: 0xFFCC0000u,
        Muted: 0xFF0000CCu,
        Background: 0xFFD8D8D8u,
        Border: 0xFFC0C0C0u);

    public static TerminalColorScheme AmstradCpcBlue { get; } = new(
        "amstrad-cpc",
        "Amstrad CPC Yellow/Blue",
        Foreground: 0xFFFFFF00u,
        Accent: 0xFF00FFFFu,
        Muted: 0xFF80FF80u,
        Background: 0xFF000080u,
        Border: 0xFF000060u);

    public static IReadOnlyList<TerminalColorScheme> All { get; } =
    [
        C64Blue,
        VgaDos,
        AmberCrt,
        GreenPhosphor,
        ZxSpectrum,
        AmstradCpcBlue
    ];
}

/// <summary>
/// High-performance unsafe bitmap terminal renderer that draws unified <see cref="RasterGlyphFont"/>
/// glyphs directly into <see cref="IRasterDisplaySurface"/> with zero per-frame allocations.
/// </summary>
[SkipLocalsInit]
internal static unsafe class RasterTerminalRenderer
{
    public static (int Columns, int Rows) ComputeGridSize(RasterDisplayConfig config, RasterGlyphFont font)
    {
        if (config.TextScreen is { } textScreen)
        {
            return (textScreen.Columns, textScreen.Rows);
        }

        int cols = Math.Max(1, config.Width / font.GlyphWidth);
        int rows = Math.Max(1, config.Height / font.GlyphHeight);
        return (cols, rows);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void RenderScene(
        IRasterDisplaySurface surface,
        RasterGlyphFont font,
        TerminalDemoScene scene,
        TerminalColorScheme colors,
        string customText,
        int tick,
        TextScreenConfig? textConfig = null)
    {
        RasterDisplayConfig config = surface.Config;
        TextScreenConfig effectiveText = textConfig ?? config.TextScreen ?? new TextScreenConfig
        {
            Columns = Math.Max(1, config.Width / font.GlyphWidth),
            Rows = Math.Max(1, config.Height / font.GlyphHeight),
            TargetDisplayAspectX = config.DisplayAspectRatio,
            TargetDisplayAspectY = 1.0
        };

        RasterDisplayConfig targetConfig = effectiveText.ToRasterConfig(font, config);
        if (targetConfig != config)
        {
            surface.Configure(targetConfig);
            config = targetConfig;
        }

        Span<uint> buffer = surface.AcquireWriteBuffer();
        int width = config.Width;
        int height = config.Height;
        if (buffer.Length < width * height)
        {
            return;
        }

        int cols = effectiveText.Columns;
        int rows = effectiveText.Rows;
        int marginX = effectiveText.BorderHorizontalPixels;
        int marginY = effectiveText.BorderVerticalPixels;

        ReadOnlySpan<byte> fontBytes = font.BitmapData.Span;
        bool cursorOn = ((tick / 20) & 1) == 0;

        fixed (uint* dst = buffer)
        fixed (byte* fontPtr = fontBytes)
        {
            // Fill outer CRT border and inner terminal background
            FillRect(dst, width, 0, 0, width, height, colors.Border);
            FillRect(dst, width, marginX, marginY, cols * font.GlyphWidth, rows * font.GlyphHeight, colors.Background);

            switch (scene)
            {
                case TerminalDemoScene.SystemBootBanner:
                    RenderBootBanner(dst, width, marginX, marginY, cols, rows, config, font, fontPtr, colors, tick, cursorOn);
                    break;

                case TerminalDemoScene.GlyphAtlasTable:
                    RenderGlyphTable(dst, width, marginX, marginY, cols, rows, config, font, fontPtr, colors);
                    break;

                case TerminalDemoScene.CustomTerminalText:
                    RenderCustomText(dst, width, marginX, marginY, cols, rows, font, fontPtr, colors, customText, cursorOn);
                    break;
            }
        }

        surface.CommitWriteBuffer();
    }

    private static void RenderBootBanner(
        uint* dst,
        int fbWidth,
        int originX,
        int originY,
        int cols,
        int rows,
        RasterDisplayConfig config,
        RasterGlyphFont font,
        byte* fontPtr,
        TerminalColorScheme colors,
        int tick,
        bool cursorOn)
    {
        int row = 0;

        DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
            $"**** WPFAPP4 RASTER TERMINAL ({cols}x{rows}) ****", colors.Accent, colors.Background, centered: true);

        if (row < rows)
        {
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                $"FONT: {font.Name}", colors.Foreground, colors.Background, centered: false);
        }

        if (row < rows)
        {
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                $"FILE: {font.FileName} ({font.GlyphWidth}x{font.GlyphHeight})", colors.Muted, colors.Background, centered: false);
        }

        if (row < rows)
        {
            string geom = string.Create(CultureInfo.InvariantCulture,
                $"MODE: {config.Width}x{config.Height} PAR {config.PixelAspectX:0.##}:{config.PixelAspectY:0.##} DAR {config.DisplayAspectRatio:F2}");
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                geom, colors.Accent, colors.Background, centered: false);
        }

        row++; // Blank line

        if (row < rows)
        {
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                "ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789", colors.Foreground, colors.Background, centered: false);
        }

        if (row < rows)
        {
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                "abcdefghijklmnopqrstuvwxyz !@#$%^&*()", colors.Foreground, colors.Background, centered: false);
        }

        if (row < rows)
        {
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                "The quick brown fox jumps over 42 dogs.", colors.Muted, colors.Background, centered: false);
        }

        row++;

        if (row < rows)
        {
            DrawLine(dst, fbWidth, originX, originY, cols, rows, row++, font, fontPtr,
                $"READY.  TICK={tick:D6}", colors.Accent, colors.Background, centered: false);
        }

        if (row < rows && cursorOn)
        {
            DrawGlyph(dst, fbWidth, originX, originY + row * font.GlyphHeight, font, fontPtr, ' ', colors.Background, colors.Foreground);
        }

        // Bottom line marker verifying exact row count (e.g. ROW 24/24 or ROW 25/25)
        if (rows >= 14)
        {
            string footer = $"GRID {cols}x{rows} | ROW {rows}/{rows} | {config.Width}x{config.Height}px";
            DrawLine(dst, fbWidth, originX, originY, cols, rows, rows - 1, font, fontPtr, footer, colors.Muted, colors.Background, centered: false);
        }
    }

    private static void RenderGlyphTable(
        uint* dst,
        int fbWidth,
        int originX,
        int originY,
        int cols,
        int rows,
        RasterDisplayConfig config,
        RasterGlyphFont font,
        byte* fontPtr,
        TerminalColorScheme colors)
    {
        DrawLine(dst, fbWidth, originX, originY, cols, rows, 0, font, fontPtr,
            $"{font.FileName} {font.GlyphWidth}x{font.GlyphHeight} ({config.Width}x{config.Height})",
            colors.Accent, colors.Background, centered: false);

        int glyphsPerRow = Math.Min(16, Math.Max(8, (cols - 4) / 2));
        int code = 0x20;
        for (int r = 2; r < rows && code <= 0x7F; r++)
        {
            string prefix = $"{code:X2}:";
            DrawTextAt(dst, fbWidth, originX, originY + r * font.GlyphHeight, cols, 0, font, fontPtr, prefix, colors.Muted, colors.Background);

            int col = 4;
            for (int i = 0; i < glyphsPerRow && code <= 0x7F && col < cols; i++, code++)
            {
                DrawGlyph(dst, fbWidth, originX + col * font.GlyphWidth, originY + r * font.GlyphHeight, font, fontPtr, (char)code, colors.Foreground, colors.Background);
                col += 2;
            }
        }
    }

    private static void RenderCustomText(
        uint* dst,
        int fbWidth,
        int originX,
        int originY,
        int cols,
        int rows,
        RasterGlyphFont font,
        byte* fontPtr,
        TerminalColorScheme colors,
        string text,
        bool cursorOn)
    {
        int col = 0;
        int row = 0;

        foreach (char ch in text)
        {
            if (row >= rows)
            {
                break;
            }

            if (ch == '\r')
            {
                continue;
            }

            if (ch == '\n')
            {
                col = 0;
                row++;
                continue;
            }

            DrawGlyph(dst, fbWidth, originX + col * font.GlyphWidth, originY + row * font.GlyphHeight, font, fontPtr, ch, colors.Foreground, colors.Background);
            col++;
            if (col >= cols)
            {
                col = 0;
                row++;
            }
        }

        if (cursorOn && row < rows && col < cols)
        {
            DrawGlyph(dst, fbWidth, originX + col * font.GlyphWidth, originY + row * font.GlyphHeight, font, fontPtr, ' ', colors.Background, colors.Accent);
        }
    }

    private static void DrawLine(
        uint* dst,
        int fbWidth,
        int originX,
        int originY,
        int cols,
        int rows,
        int row,
        RasterGlyphFont font,
        byte* fontPtr,
        string text,
        uint fg,
        uint bg,
        bool centered)
    {
        if (row < 0 || row >= rows)
        {
            return;
        }

        int startCol = centered && text.Length < cols ? (cols - text.Length) >> 1 : 0;
        DrawTextAt(dst, fbWidth, originX, originY + row * font.GlyphHeight, cols, startCol, font, fontPtr, text, fg, bg);
    }

    private static void DrawTextAt(
        uint* dst,
        int fbWidth,
        int originX,
        int yPx,
        int maxCols,
        int startCol,
        RasterGlyphFont font,
        byte* fontPtr,
        string text,
        uint fg,
        uint bg)
    {
        int col = startCol;
        int glyphW = font.GlyphWidth;
        for (int i = 0; i < text.Length && col < maxCols; i++, col++)
        {
            DrawGlyph(dst, fbWidth, originX + col * glyphW, yPx, font, fontPtr, text[i], fg, bg);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private static void DrawGlyph(
        uint* dst,
        int fbWidth,
        int xPx,
        int yPx,
        RasterGlyphFont font,
        byte* fontPtr,
        char ch,
        uint fg,
        uint bg)
    {
        char normalized = ch switch
        {
            '×' => 'x',
            '•' => '*',
            '→' => '>',
            _ => ch
        };
        int code = normalized < font.GlyphCount ? normalized : '?';
        int glyphW = font.GlyphWidth;
        int glyphH = font.GlyphHeight;
        int bytesPerRow = font.BytesPerRow;
        byte* glyph = fontPtr + code * font.BytesPerGlyph;

        if (glyphW == 8 && bytesPerRow == 1)
        {
            // Fast 8-pixel-wide unrolled hot path (covers VGA 8x16, BIOS 8x8, PSF 8x16, C64 8x8, ZX 8x8)
            for (int gy = 0; gy < glyphH; gy++)
            {
                byte bits = glyph[gy];
                uint* row = dst + (nint)(yPx + gy) * fbWidth + xPx;
                row[0] = (bits & 0x80) != 0 ? fg : bg;
                row[1] = (bits & 0x40) != 0 ? fg : bg;
                row[2] = (bits & 0x20) != 0 ? fg : bg;
                row[3] = (bits & 0x10) != 0 ? fg : bg;
                row[4] = (bits & 0x08) != 0 ? fg : bg;
                row[5] = (bits & 0x04) != 0 ? fg : bg;
                row[6] = (bits & 0x02) != 0 ? fg : bg;
                row[7] = (bits & 0x01) != 0 ? fg : bg;
            }

            return;
        }

        for (int gy = 0; gy < glyphH; gy++)
        {
            byte* gRow = glyph + gy * bytesPerRow;
            uint* row = dst + (nint)(yPx + gy) * fbWidth + xPx;
            for (int gx = 0; gx < glyphW; gx++)
            {
                byte b = gRow[gx >> 3];
                row[gx] = (b & (0x80 >> (gx & 7))) != 0 ? fg : bg;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FillRect(uint* dst, int fbWidth, int x, int y, int w, int h, uint color)
    {
        for (int row = 0; row < h; row++)
        {
            new Span<uint>(dst + (nint)(y + row) * fbWidth + x, w).Fill(color);
        }
    }
}
