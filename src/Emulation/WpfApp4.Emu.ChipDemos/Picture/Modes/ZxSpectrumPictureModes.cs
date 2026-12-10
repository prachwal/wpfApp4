using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Pamięć ekranu ZX Spectrum czytana przez <see cref="ZxUla"/>: bitmapa 6144 bajtów w układzie, w którym adres wiersza to
/// 010 Y7 Y6 Y2 Y1 Y0 Y5 Y4 Y3 (trzy „trzecie” ekranu, w nich wiersze znaku, w nich linie), potem 768 bajtów atrybutów
/// (FLASH, BRIGHT, PAPER 3 bity, INK 3 bity) po jednym na komórkę 8×8.
/// </summary>
internal static class ZxScreen
{
    public const int Size = 0x1B00;

    public static int BitmapOffset(int y, int column) => ((y & 0xC0) << 5) | ((y & 7) << 8) | ((y & 0x38) << 2) | column;

    public static int AttributeOffset(int row, int column) => 0x1800 + row * 32 + column;

    public static byte Attribute(int ink, int paper, bool bright, bool flash) =>
        (byte)((flash ? 0x80 : 0) | (bright ? 0x40 : 0) | ((paper & 7) << 3) | (ink & 7));

    public static void SetPixel(byte[] vram, int x, int y) => vram[BitmapOffset(y, x >> 3)] |= (byte)(0x80 >> (x & 7));
}

/// <summary>
/// ULA ZX Spectrum: 256×192, w każdej komórce 8×8 dwa kolory (INK i PAPER) z jednej połowy palety (zwykłe 0–7 albo jasne 8–15, bit BRIGHT dotyczy obu naraz).
/// Dla komórki sprawdzamy obie połowy i bierzemy tę, która mniej myli się względem obrazu; ramkę (352×296 z ramką) renderuje <see cref="ZxUla"/>,
/// kolor ramki pozostaje czarny. FLASH jest wyłączony, więc ramka jest stała.
/// </summary>
public sealed class ZxSpectrumPictureMode : PictureMode
{
    private static readonly int[] Normal = [.. Enumerable.Range(0, 8)];
    private static readonly int[] Bright = [.. Enumerable.Range(8, 8)];

    public override string Id => "ula";
    public override string Title => "ZX Spectrum 256×192, 2 kolory z 8 + BRIGHT na komórkę 8×8";
    public override int Width => 256;
    public override int Height => 192;

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var palette = ZxUla.PaletteBgra;
        var normal = Quantizer.ChooseCellColors(fitted, palette, 8, 8, 2, Normal, []);
        var bright = Quantizer.ChooseCellColors(fitted, palette, 8, 8, 2, Bright, []);
        var cellsX = Width / 8;
        var chosen = new int[normal.Length][];
        for (var cell = 0; cell < chosen.Length; cell++)
            chosen[cell] = Cost(fitted, palette, cell, cellsX, normal[cell]) <= Cost(fitted, palette, cell, cellsX, bright[cell]) ? normal[cell] : bright[cell];

        var indices = Quantizer.Map(fitted, palette, dither, 8, 8, chosen);
        var vram = new byte[ZxScreen.Size];
        for (var cell = 0; cell < chosen.Length; cell++)
        {
            var isBright = chosen[cell][0] >= 8;
            vram[ZxScreen.AttributeOffset(cell / cellsX, cell % cellsX)] = ZxScreen.Attribute(chosen[cell][1] & 7, chosen[cell][0] & 7, isBright, flash: false);
        }

        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
            if (indices[y * Width + x] == chosen[(y >> 3) * cellsX + (x >> 3)][1]) ZxScreen.SetPixel(vram, x, y);

        var pixels = new uint[ZxUla.FrameWidth * ZxUla.FrameHeight];
        new ZxUla().RenderFrame(vram, pixels);

        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(ZxUla.FrameWidth, ZxUla.FrameHeight, pixels, 0),
            OriginX: ZxUla.ActiveLeft, OriginY: ZxUla.ActiveTop, ScaleX: 1, ScaleY: 1, Width, Height, expected);
    }

    private static double Cost(PictureImage image, uint[] palette, int cell, int cellsX, int[] colors)
    {
        double total = 0;
        for (var y = (cell / cellsX) * 8; y < (cell / cellsX) * 8 + 8; y++)
        for (var x = (cell % cellsX) * 8; x < (cell % cellsX) * 8 + 8; x++)
        {
            var pixel = image[x, y];
            double r = (pixel >> 16) & 0xFF, g = (pixel >> 8) & 0xFF, b = pixel & 0xFF;
            total += Math.Min(Quantizer.Distance(r, g, b, palette[colors[0]]), Quantizer.Distance(r, g, b, palette[colors[1]]));
        }
        return total;
    }
}
