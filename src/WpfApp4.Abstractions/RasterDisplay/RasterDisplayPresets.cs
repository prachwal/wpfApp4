namespace WpfApp4.RasterDisplay;

/// <summary>
/// Named display preset pairing a display label with a <see cref="RasterDisplayConfig"/>.
/// </summary>
public sealed record RasterDisplayPreset(string Id, string Name, RasterDisplayConfig Config);

/// <summary>
/// Built-in retro computer, console, and arcade display geometry presets.
/// </summary>
public static class RasterDisplayPresets
{
    public static RasterDisplayPreset VgaMode13h { get; } = new(
        "vga-13h",
        "VGA Mode 13h (320×200, 40×25, PAR 5:6 → 4:3)",
        new RasterDisplayConfig
        {
            Width = 320,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 6.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 40, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset AmigaPalLoRes { get; } = new(
        "amiga-pal",
        "Amiga PAL Lo-Res (320×256, 40×16, PAR 16:15)",
        new RasterDisplayConfig
        {
            Width = 320,
            Height = 256,
            PixelAspectX = 16.0,
            PixelAspectY = 15.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 40, Rows = 16, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset NesNtsc { get; } = new(
        "nes-ntsc",
        "NES NTSC (256×240, 32×30, PAR 8:7, 8-bit LUT)",
        new RasterDisplayConfig
        {
            Width = 256,
            Height = 240,
            PixelAspectX = 8.0,
            PixelAspectY = 7.0,
            PixelFormat = RasterPixelFormat.Indexed8,
            TextScreen = new TextScreenConfig { Columns = 32, Rows = 30, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset C64Pal { get; } = new(
        "c64-pal",
        "Commodore 64 PAL (320×200, 40×25, PAR 15:16)",
        new RasterDisplayConfig
        {
            Width = 320,
            Height = 200,
            PixelAspectX = 15.0,
            PixelAspectY = 16.0,
            PixelFormat = RasterPixelFormat.Indexed8,
            TextScreen = new TextScreenConfig { Columns = 40, Rows = 25, TargetDisplayAspectX = 3.0, TargetDisplayAspectY = 2.0 }
        });

    public static RasterDisplayPreset GameBoy { get; } = new(
        "gameboy",
        "Game Boy / GBC (160×144, 20×18, PAR 1:1, RGB565)",
        new RasterDisplayConfig
        {
            Width = 160,
            Height = 144,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            PixelFormat = RasterPixelFormat.Rgb565,
            TextScreen = new TextScreenConfig { Columns = 20, Rows = 18, TargetDisplayAspectX = 10.0, TargetDisplayAspectY = 9.0 }
        });

    public static RasterDisplayPreset CgaHiRes { get; } = new(
        "cga-hires",
        "IBM CGA (80×25, 640×200, 8×8 ROM, PAR 5:12 → 4:3)",
        new RasterDisplayConfig
        {
            Width = 640,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 12.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 80, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset IbmVgaText { get; } = new(
        "vga-text",
        "IBM VGA Text (80×25, 640×400, 8×16, PAR 5:6 → 4:3)",
        new RasterDisplayConfig
        {
            Width = 640,
            Height = 400,
            PixelAspectX = 5.0,
            PixelAspectY = 6.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 80, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset ArcadeTate { get; } = new(
        "arcade-tate",
        "Arcade TATE (224×288, 28×36, PAR 1:1, 90°)",
        new RasterDisplayConfig
        {
            Width = 224,
            Height = 288,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            Rotation = RasterRotation.Rotate90,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 28, Rows = 36, TargetDisplayAspectX = 7.0, TargetDisplayAspectY = 9.0 }
        });

    public static RasterDisplayPreset DecVt100 { get; } = new(
        "dec-vt100",
        "DEC VT100 (80×24, 10×10 ROM, Green P31)",
        new RasterDisplayConfig
        {
            Width = 800,
            Height = 240,
            PixelAspectX = 2.0,
            PixelAspectY = 5.0,
            MonitorMode = RasterMonitorMode.MonochromeGreen,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 80, Rows = 24, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset IbmMdaHercules { get; } = new(
        "ibm-mda",
        "IBM MDA / Hercules (80×25, 8×14 ROM, Amber P3)",
        new RasterDisplayConfig
        {
            Width = 640,
            Height = 350,
            PixelAspectX = 35.0,
            PixelAspectY = 48.0,
            MonitorMode = RasterMonitorMode.MonochromeAmber,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 80, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset Apple1 { get; } = new(
        "apple-1",
        "Apple I (40×24, 7×8 ROM, B&W P4)",
        new RasterDisplayConfig
        {
            Width = 280,
            Height = 192,
            PixelAspectX = 32.0,
            PixelAspectY = 35.0,
            MonitorMode = RasterMonitorMode.MonochromeWhite,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 40, Rows = 24, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset Kaypro10 { get; } = new(
        "kaypro-10",
        "Kaypro 10 CP/M (80×24, 640×384, 8×16 ROM, Green P31)",
        new RasterDisplayConfig
        {
            Width = 640,
            Height = 384,
            PixelAspectX = 4.0,
            PixelAspectY = 5.0,
            MonitorMode = RasterMonitorMode.MonochromeGreen,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 80, Rows = 24, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset ZxSpectrum { get; } = new(
        "zx-spectrum",
        "ZX Spectrum 48K/128K (32×24, 256×192, 8×8, PAR 1:1 → 4:3)",
        new RasterDisplayConfig
        {
            Width = 256,
            Height = 192,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 32, Rows = 24, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        });

    public static RasterDisplayPreset AmstradCpc { get; } = new(
        "amstrad-cpc",
        "Amstrad CPC 464/6128 (Mode 0/1/2, 8×8 ROM, 4:3)",
        CreateAmstradCpcConfig(mode: 1));

    /// <summary>
    /// Creates an authentic Amstrad CPC hardware video mode configuration preserving exact 4:3 CRT aspect ratio:
    /// Mode 0 = 20×25 (160×200, PAR 5:3), Mode 1 = 40×25 (320×200, PAR 5:6), Mode 2 = 80×25 (640×200, PAR 5:12).
    /// </summary>
    public static RasterDisplayConfig CreateAmstradCpcConfig(int mode) => mode switch
    {
        0 => new RasterDisplayConfig
        {
            Width = 160,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 3.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 20, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        },
        2 => new RasterDisplayConfig
        {
            Width = 640,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 12.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 80, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        },
        _ => new RasterDisplayConfig
        {
            Width = 320,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 6.0,
            PixelFormat = RasterPixelFormat.Bgra32,
            TextScreen = new TextScreenConfig { Columns = 40, Rows = 25, TargetDisplayAspectX = 4.0, TargetDisplayAspectY = 3.0 }
        }
    };

    public static IReadOnlyList<RasterDisplayPreset> All { get; } =
    [
        VgaMode13h,
        AmigaPalLoRes,
        NesNtsc,
        C64Pal,
        ZxSpectrum,
        AmstradCpc,
        GameBoy,
        CgaHiRes,
        IbmVgaText,
        ArcadeTate,
        DecVt100,
        IbmMdaHercules,
        Apple1,
        Kaypro10
    ];
}
