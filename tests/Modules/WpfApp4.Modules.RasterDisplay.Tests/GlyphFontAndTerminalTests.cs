using System.IO;
using WpfApp4.Modules.RasterDisplay.Glyphs;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed class GlyphFontAndTerminalTests
{
    private static IGlyphFontSource[] CreateAllFontSources() =>
    [
        new IbmVga16FontSource(),
        new IbmBios8FontSource(),
        new LinuxPsfFontSource(),
        new Commodore64LowerFontSource(),
        new ZxSpectrumCh8FontSource()
    ];

    // Pełne znaki poza spacją: wystarcza do sprawdzenia renderera i geometrii bez plików fontów.
    private static RasterGlyphFont SyntheticFont(IGlyphFontSource source, int length)
    {
        byte[] raw = new byte[length];
        Array.Fill(raw, (byte)0x7E);
        raw.AsSpan(' ' * (length / 256), length / 256).Clear();
        return ((GlyphFontSourceBase)source).Parse(raw);
    }

    [Fact]
    public void AllBinaryFontSources_LoadRealAssetsAndProduceUnifiedNonEmptyAsciiGlyphs()
    {
        foreach (IGlyphFontSource source in CreateAllFontSources())
        {
            RasterGlyphFont font;
            try
            {
                font = source.Load();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                continue; // fonty leżą tylko lokalnie w roms/fonts
            }

            Assert.Equal(source.Id, font.Id);
            Assert.Equal(256, font.GlyphCount);
            Assert.Equal(8, font.GlyphWidth);
            Assert.True(font.GlyphHeight is 8 or 16);

            // Space should be blank
            ReadOnlySpan<byte> space = font.GetGlyphRows(' ');
            Assert.All(space.ToArray(), b => Assert.Equal(0, b));

            // Printable ASCII characters must have lit pixels
            Assert.Contains(font.GetGlyphRows('A').ToArray(), b => b != 0);
            Assert.Contains(font.GetGlyphRows('a').ToArray(), b => b != 0);
            Assert.Contains(font.GetGlyphRows('0').ToArray(), b => b != 0);
            Assert.Contains(font.GetGlyphRows('!').ToArray(), b => b != 0);

            // Uppercase 'A' and lowercase 'a' should be distinct glyphs
            Assert.NotEqual(font.GetGlyphRows('A').ToArray(), font.GetGlyphRows('a').ToArray());
        }
    }

    [Fact]
    public void RasterTerminalRenderer_RendersScenesAcrossAllPresetsPreservingGridAndColors()
    {
        RasterGlyphFont[] sources =
        [
            SyntheticFont(new IbmVga16FontSource(), 4096),
            SyntheticFont(new IbmBios8FontSource(), 2048)
        ];
        RasterDisplayPreset[] presets =
        [
            RasterDisplayPresets.VgaMode13h,
            RasterDisplayPresets.C64Pal,
            RasterDisplayPresets.AmigaPalLoRes,
            RasterDisplayPresets.NesNtsc,
            RasterDisplayPresets.GameBoy,
            RasterDisplayPresets.CgaHiRes
        ];

        for (int i = 0; i < presets.Length; i++)
        {
            RasterDisplayPreset preset = presets[i];
            RasterGlyphFont font = sources[i % sources.Length];
            TripleBufferedRasterSurface surface = new(preset.Config);
            TerminalColorScheme colors = TerminalColorSchemes.All[i % TerminalColorSchemes.All.Count];

            RasterTerminalRenderer.RenderScene(
                surface,
                font,
                TerminalDemoScene.SystemBootBanner,
                colors,
                "HELLO",
                tick: 1);

            RasterDisplayConfig active = surface.Config;
            uint[] captured = new uint[active.Width * active.Height];
            Assert.True(surface.TryCopyCurrentFrameBgra32(captured, out RasterDisplayConfig cfg));
            Assert.Equal(active, cfg);

            // Verify both background and foreground/accent pixels were drawn
            Assert.Contains(colors.Background, captured);
            Assert.True(captured.Contains(colors.Foreground) || captured.Contains(colors.Accent));
        }
    }

    [Fact]
    public void RasterTerminalRenderer_RendersGlyphTableAndCustomTextScenes()
    {
        RasterGlyphFont c64Font = SyntheticFont(new IbmBios8FontSource(), 2048);
        TripleBufferedRasterSurface surface = new(RasterDisplayPresets.C64Pal.Config);

        RasterTerminalRenderer.RenderScene(surface, c64Font, TerminalDemoScene.GlyphAtlasTable, TerminalColorSchemes.C64Blue, string.Empty, tick: 0);
        uint[] tableFrame = new uint[320 * 200];
        Assert.True(surface.TryCopyCurrentFrameBgra32(tableFrame, out _));
        Assert.Contains(TerminalColorSchemes.C64Blue.Foreground, tableFrame);

        RasterTerminalRenderer.RenderScene(surface, c64Font, TerminalDemoScene.CustomTerminalText, TerminalColorSchemes.AmberCrt, "HELLO C64!\nLINE 2", tick: 0);
        uint[] customFrame = new uint[320 * 200];
        Assert.True(surface.TryCopyCurrentFrameBgra32(customFrame, out _));
        Assert.Contains(TerminalColorSchemes.AmberCrt.Foreground, customFrame);
        Assert.Contains(TerminalColorSchemes.AmberCrt.Background, customFrame);
    }

    [Fact]
    public void ExternalRomFontSources_ParseAuthenticFormatsIntoUnifiedGlyphs()
    {
        // DEC VT100 10x10 dot-stretched parser
        byte[] vtRom = new byte[DecVt100RomFontSource.ExpectedByteLength];
        vtRom['A' * 16 + 0] = 0b00011000;
        vtRom['A' * 16 + 1] = 0b00100100;
        RasterGlyphFont vtFont = new DecVt100RomFontSource().Parse(vtRom);
        Assert.Equal(10, vtFont.GlyphWidth);
        Assert.Equal(10, vtFont.GlyphHeight);
        Assert.Equal(2, vtFont.BytesPerRow);
        Assert.Contains(vtFont.GetGlyphRows('A').ToArray(), b => b != 0);

        // Apple I Signetics 2513 7x8 mirrored uppercase parser
        byte[] appleRom = new byte[Apple1RomFontSource.ExpectedByteLength];
        appleRom['A' * 8 + 1] = 0b00001110;
        RasterGlyphFont appleFont = new Apple1RomFontSource().Parse(appleRom);
        Assert.Equal(7, appleFont.GlyphWidth);
        Assert.Equal(8, appleFont.GlyphHeight);
        Assert.Equal(appleFont.GetGlyphRows('A').ToArray(), appleFont.GetGlyphRows('a').ToArray());
        Assert.Contains(appleFont.GetGlyphRows('A').ToArray(), b => b != 0);

        // IBM MDA 8x14 parser
        byte[] mdaRom = new byte[IbmMda14RomFontSource.ExpectedByteLength];
        mdaRom['A' * 14 + 2] = 0x3C;
        RasterGlyphFont mdaFont = new IbmMda14RomFontSource().Parse(mdaRom);
        Assert.Equal(8, mdaFont.GlyphWidth);
        Assert.Equal(14, mdaFont.GlyphHeight);
        Assert.Equal(0x3C, mdaFont.GetGlyphRows('A')[2]);

        // Kaypro 10 8x16 parser
        byte[] kayproRom = new byte[Kaypro10RomFontSource.ExpectedByteLength];
        kayproRom['A' * 16 + 3] = 0x7E;
        RasterGlyphFont kayproFont = new Kaypro10RomFontSource().Parse(kayproRom);
        Assert.Equal(8, kayproFont.GlyphWidth);
        Assert.Equal(16, kayproFont.GlyphHeight);
        Assert.Equal(0x7E, kayproFont.GetGlyphRows('A')[3]);

        // Amstrad CPC 464/6128 8x8 ROM font table at 0x3800
        byte[] cpcRom = new byte[AmstradCpcRomFontSource.MinRomLength];
        cpcRom[AmstradCpcRomFontSource.FontTableOffset + 'A' * 8 + 4] = 0x7E;
        RasterGlyphFont cpcFont = new AmstradCpcRomFontSource().Parse(cpcRom);
        Assert.Equal(8, cpcFont.GlyphWidth);
        Assert.Equal(8, cpcFont.GlyphHeight);
        Assert.Equal(0x7E, cpcFont.GetGlyphRows('A')[4]);
    }

    [Fact]
    public void TextScreenConfig_ComputesExactFramebufferPixelsAndParFor80x25And80x24()
    {
        RasterGlyphFont vga16 = SyntheticFont(new IbmVga16FontSource(), 4096);
        RasterGlyphFont bios8 = SyntheticFont(new IbmBios8FontSource(), 2048);

        TextScreenConfig mode80x25 = new() { Columns = 80, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 };
        RasterDisplayConfig vgaCfg = mode80x25.ToRasterConfig(vga16, new RasterDisplayConfig());
        Assert.Equal(640, vgaCfg.Width);
        Assert.Equal(400, vgaCfg.Height);
        Assert.Equal(5.0, vgaCfg.PixelAspectX);
        Assert.Equal(6.0, vgaCfg.PixelAspectY);
        Assert.Equal(4.0 / 3.0, vgaCfg.DisplayAspectRatio, precision: 6);

        // Same 80x25 text screen with 8x8 font -> 640x200 with PAR 5:12 (still exact 4:3!)
        RasterDisplayConfig cgaCfg = mode80x25.ToRasterConfig(bios8, new RasterDisplayConfig());
        Assert.Equal(640, cgaCfg.Width);
        Assert.Equal(200, cgaCfg.Height);
        Assert.Equal(5.0, cgaCfg.PixelAspectX);
        Assert.Equal(12.0, cgaCfg.PixelAspectY);
        Assert.Equal(4.0 / 3.0, cgaCfg.DisplayAspectRatio, precision: 6);

        // 80x24 with 8x16 font -> 640x384 with PAR 4:5 (exact 4:3!)
        TextScreenConfig mode80x24 = new() { Columns = 80, Rows = 24, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 };
        RasterDisplayConfig vtCfg = mode80x24.ToRasterConfig(vga16, new RasterDisplayConfig());
        Assert.Equal(640, vtCfg.Width);
        Assert.Equal(384, vtCfg.Height);
        Assert.Equal(4.0, vtCfg.PixelAspectX);
        Assert.Equal(5.0, vtCfg.PixelAspectY);
        Assert.Equal(4.0 / 3.0, vtCfg.DisplayAspectRatio, precision: 6);
    }
}
