using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>Kolory RGBI (CGA, monitor 5153 z poprawką brązu) jako ARGB, indeksy 0–15; wspólne dla trybów kart PC z 16 kolorami stałymi.</summary>
public static class PictureColors
{
    public static readonly uint[] Rgbi =
    [
        0xFF000000, 0xFF0000AA, 0xFF00AA00, 0xFF00AAAA, 0xFFAA0000, 0xFFAA00AA, 0xFFAA5500, 0xFFAAAAAA,
        0xFF555555, 0xFF5555FF, 0xFF55FF55, 0xFF55FFFF, 0xFFFF5555, 0xFFFF55FF, 0xFFFFFF55, 0xFFFFFFFF,
    ];
}

/// <summary>
/// CGA 320×200 z 4 kolorami: tło czarne + trzy kolory wybranej palety (0: zielony/czerwony/brązowy, 1: cyjan/magenta/biały), jasne lub ciemne.
/// Rejestry 3D8h/3D9h i VRAM (parzyste linie od 0000h, nieparzyste od 2000h, 4 piksele w bajcie) programowane przez <see cref="PcVideo"/>.
/// </summary>
public sealed class Cga320PictureMode(int palette, bool bright) : PictureMode
{
    private static readonly int[][] PaletteColors = [[2, 4, 6], [3, 5, 7]];

    public override string Id => $"320-p{palette}{(bright ? "h" : "l")}";
    public override string Title => $"CGA 320×200, 4 kolory, paleta {palette}{(bright ? " jasna" : "")}";
    public override int Width => 320;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (320.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var colors = new[] { 0, PaletteColors[palette][0] | (bright ? 8 : 0), PaletteColors[palette][1] | (bright ? 8 : 0), PaletteColors[palette][2] | (bright ? 8 : 0) };
        var rgb = colors.Select(static index => PictureColors.Rgbi[index]).ToArray();
        var indices = Quantizer.Map(fitted, rgb, dither);

        var video = new PcVideo();
        video.SetCgaMode(0x0A);                                                     // grafika 320×200, obraz włączony
        video.SetCgaColorSelect((byte)((palette == 1 ? 0x20 : 0) | (bright ? 0x10 : 0)));
        for (var y = 0; y < Height; y++)
        for (var column = 0; column < 80; column++)
        {
            var value = 0;
            for (var pixel = 0; pixel < 4; pixel++) value |= indices[y * Width + column * 4 + pixel] << (6 - 2 * pixel);
            video.Write((uint)(((y & 1) * 0x2000) + ((y >> 1) * 80) + column), (byte)value);
        }

        var raster = new byte[640 * 200];
        video.CopyGraphicsFrameTo(raster);
        var frame = new DemoFrame(640, 200, raster.Select(static index => PictureColors.Rgbi[index]).ToArray(), 0);
        return new PictureRender(frame, 0, 0, 2, 1, Width, Height, indices.Select(index => rgb[index]).ToArray());
    }
}

/// <summary>CGA 640×200, 2 kolory (czarny i biały).</summary>
public sealed class Cga640PictureMode : PictureMode
{
    public override string Id => "640";
    public override string Title => "CGA 640×200, 2 kolory";
    public override int Width => 640;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (640.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        uint[] rgb = [PictureColors.Rgbi[0], PictureColors.Rgbi[15]];
        var indices = Quantizer.Map(fitted, rgb, dither);

        var video = new PcVideo();
        video.SetCgaMode(0x1A);                      // grafika 640×200, obraz włączony
        video.SetCgaColorSelect(0x0F);               // kolor pierwszego planu: biały
        for (var y = 0; y < Height; y++)
        for (var column = 0; column < 80; column++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++) value |= indices[y * Width + column * 8 + bit] << (7 - bit);
            video.Write((uint)(((y & 1) * 0x2000) + ((y >> 1) * 80) + column), (byte)value);
        }

        var raster = new byte[640 * 200];
        video.CopyGraphicsFrameTo(raster);
        var frame = new DemoFrame(640, 200, raster.Select(static index => PictureColors.Rgbi[index]).ToArray(), 0);
        return new PictureRender(frame, 0, 0, 1, 1, Width, Height, indices.Select(index => rgb[index]).ToArray());
    }
}
