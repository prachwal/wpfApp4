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
        "VGA Mode 13h (320×200, PAR 5:6 → 4:3)",
        new RasterDisplayConfig
        {
            Width = 320,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 6.0,
            PixelFormat = RasterPixelFormat.Bgra32
        });

    public static RasterDisplayPreset AmigaPalLoRes { get; } = new(
        "amiga-pal",
        "Amiga PAL Lo-Res (320×256, PAR 16:15)",
        new RasterDisplayConfig
        {
            Width = 320,
            Height = 256,
            PixelAspectX = 16.0,
            PixelAspectY = 15.0,
            PixelFormat = RasterPixelFormat.Bgra32
        });

    public static RasterDisplayPreset NesNtsc { get; } = new(
        "nes-ntsc",
        "NES NTSC (256×240, PAR 8:7, 8-bit LUT)",
        new RasterDisplayConfig
        {
            Width = 256,
            Height = 240,
            PixelAspectX = 8.0,
            PixelAspectY = 7.0,
            PixelFormat = RasterPixelFormat.Indexed8
        });

    public static RasterDisplayPreset C64Pal { get; } = new(
        "c64-pal",
        "Commodore 64 PAL (320×200, PAR 15:16, 8-bit LUT)",
        new RasterDisplayConfig
        {
            Width = 320,
            Height = 200,
            PixelAspectX = 15.0,
            PixelAspectY = 16.0,
            PixelFormat = RasterPixelFormat.Indexed8
        });

    public static RasterDisplayPreset GameBoy { get; } = new(
        "gameboy",
        "Game Boy / GBC (160×144, PAR 1:1, RGB565)",
        new RasterDisplayConfig
        {
            Width = 160,
            Height = 144,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            PixelFormat = RasterPixelFormat.Rgb565
        });

    public static RasterDisplayPreset CgaHiRes { get; } = new(
        "cga-hires",
        "CGA / EGA (640×200, PAR 5:12 → 4:3)",
        new RasterDisplayConfig
        {
            Width = 640,
            Height = 200,
            PixelAspectX = 5.0,
            PixelAspectY = 12.0,
            PixelFormat = RasterPixelFormat.Bgra32
        });

    public static RasterDisplayPreset ArcadeTate { get; } = new(
        "arcade-tate",
        "Arcade TATE (224×288, PAR 1:1, 90°)",
        new RasterDisplayConfig
        {
            Width = 224,
            Height = 288,
            PixelAspectX = 1.0,
            PixelAspectY = 1.0,
            Rotation = RasterRotation.Rotate90,
            PixelFormat = RasterPixelFormat.Bgra32
        });

    public static IReadOnlyList<RasterDisplayPreset> All { get; } =
    [
        VgaMode13h,
        AmigaPalLoRes,
        NesNtsc,
        C64Pal,
        GameBoy,
        CgaHiRes,
        ArcadeTate
    ];
}
