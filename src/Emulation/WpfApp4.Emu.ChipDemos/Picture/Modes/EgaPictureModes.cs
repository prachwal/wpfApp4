using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Wspólne programowanie EGA przez porty (sekwenser, CRTC, grafika, atrybuty) i zapis planarny przez <see cref="EgaAdapter.WriteMemory"/>.
/// Kolory: 6-bitowy kod rgbRGB (B=1, G=2, R=4, b=8, g=16, r=32); każdy kanał = (bit podstawowy ? AAh : 0) + (bit wtórny ? 55h : 0).
/// </summary>
public abstract class EgaPictureMode : PictureMode
{
    private const uint ApertureA000 = 0xA0000;

    /// <summary>64 kolory EGA jako ARGB; indeks = kod rgbRGB.</summary>
    protected static readonly uint[] Ega64 = [.. Enumerable.Range(0, 64).Select(static code => RgbToArgb(code))];

    protected static uint RgbToArgb(int code)
    {
        var red = (((code >> 2) & 1) * 0xAA) + (((code >> 5) & 1) * 0x55);
        var green = (((code >> 1) & 1) * 0xAA) + (((code >> 4) & 1) * 0x55);
        var blue = ((code & 1) * 0xAA) + (((code >> 3) & 1) * 0x55);
        return 0xFF000000u | ((uint)red << 16) | ((uint)green << 8) | (uint)blue;
    }

    /// <summary>Programuje sekwenser, CRTC, grafikę i tryb 16 kolorów z zadanymi wymiarami; palety atrybutów ustawia wywołujący.</summary>
    protected static EgaAdapter Setup(int chars, int lines, byte offset)
    {
        var ega = new EgaAdapter();
        Crtc(ega, 1, (byte)(chars - 1));
        Crtc(ega, 0x12, (byte)((lines - 1) & 0xFF));
        Crtc(ega, 7, (byte)(((((lines - 1) >> 8) & 1) << 1) | 0x10));   // bit 1: bit 8 wysokości; bit 4: bit 8 linii porównania
        Crtc(ega, 9, 0x00);
        Crtc(ega, 0x13, offset);                                         // pitch w słowach (chars / 2)
        Crtc(ega, 0x18, 0xFF);                                           // linia porównania 1FFh = bez split screen
        Seq(ega, 2, 0x0F);
        Seq(ega, 4, 0x06);
        Gc(ega, 5, 0x00);
        Gc(ega, 6, 0x05);                                                // grafika, okno A0000h 64 KiB
        Gc(ega, 7, 0x0F);
        Gc(ega, 8, 0xFF);
        Ac(ega, 0x12, 0x0F);
        return ega;
    }

    /// <summary>Zapis planarny: bit x (MSB pierwszy) każdego wiersza, płaszczyzna p = bit p koloru.</summary>
    protected static void WritePlanes(EgaAdapter ega, byte[] indices, int width, int height, int bytesPerRow)
    {
        var planes = new byte[4][];
        for (var plane = 0; plane < 4; plane++) planes[plane] = new byte[bytesPerRow * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var address = (y * bytesPerRow) + (x >> 3);
            var bit = (byte)(0x80 >> (x & 7));
            var index = indices[(y * width) + x];
            for (var plane = 0; plane < 4; plane++)
                if (((index >> plane) & 1) != 0) planes[plane][address] |= bit;
        }
        for (var plane = 0; plane < 4; plane++)
        {
            Seq(ega, 2, (byte)(1 << plane));
            for (var address = 0; address < planes[plane].Length; address++)
                ega.WriteMemory(ApertureA000 + (uint)address, planes[plane][address]);
        }
        Seq(ega, 2, 0x0F);
    }

    /// <summary>Klatka adaptera (kody rgbRGB 6-bit po paletach) jako ARGB.</summary>
    protected static uint[] ReadFrame(EgaAdapter ega)
    {
        var raw = new byte[ega.GraphicsWidth * ega.GraphicsHeight];
        ega.CopyGraphicsFrameTo(raw);
        return [.. raw.Select(static code => RgbToArgb(code))];
    }

    private static void Crtc(EgaAdapter ega, byte index, byte value) { ega.Out(0x3D4, index); ega.Out(0x3D5, value); }
    private static void Seq(EgaAdapter ega, byte index, byte value) { ega.Out(0x3C4, index); ega.Out(0x3C5, value); }
    private static void Gc(EgaAdapter ega, byte index, byte value) { ega.Out(0x3CE, index); ega.Out(0x3CF, value); }

    /// <summary>Zapis rejestru atrybutów: najpierw odczyt statusu zeruje przerzutnik indeks/dane, potem indeks z bitem PAS i dane.</summary>
    private static void Ac(EgaAdapter ega, byte index, byte value)
    {
        ega.In(0x3DA);
        ega.Out(0x3C0, (byte)(index | 0x20));
        ega.Out(0x3C0, value);
    }

    /// <summary>Rejestr atrybutów palety (0–15) jako wpis z palety: wartość 6-bitowa (kod rgbRGB).</summary>
    protected static void SetPaletteRegister(EgaAdapter ega, int color, byte value) => Ac(ega, (byte)color, value);
}

/// <summary>
/// EGA 0Dh (320×200×16) i 0Eh (640×200×16). W trybach 200-liniowych monitor pracuje jak CGA (RGBI): rejestry palety 0–7 i 10h–17h
/// (bit 4 = intensywność), jak w <see cref="EgaAdapter.CgaMonitorColor"/>. Kolory to 16 stałych kolorów RGBI (<see cref="PictureColors.Rgbi"/>).
/// </summary>
public sealed class Ega200PictureMode(bool hires) : EgaPictureMode
{
    public override string Id => hires ? "0e" : "0d";
    public override string Title => hires ? "EGA 640×200×16 (0Eh), kolory CGA" : "EGA 320×200×16 (0Dh), kolory CGA";
    public override int Width => hires ? 640 : 320;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / ((double)Width / Height);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var indices = Quantizer.Map(fitted, PictureColors.Rgbi, dither);
        var bytesPerRow = hires ? 80 : 40;

        var ega = Setup(bytesPerRow, 200, (byte)(bytesPerRow / 2));
        for (var color = 0; color < 16; color++)
            SetPaletteRegister(ega, color, (byte)(color < 8 ? color : 0x10 + color - 8));   // jak BIOS/gry CGA: 0–7 i 10h–17h
        WritePlanes(ega, indices, Width, Height, bytesPerRow);

        var pixels = ReadFrame(ega);
        var expected = indices.Select(static index => PictureColors.Rgbi[index]).ToArray();
        return new PictureRender(new DemoFrame(ega.GraphicsWidth, ega.GraphicsHeight, pixels, 0), 0, 0, 1, 1, Width, Height, expected);
    }
}

/// <summary>
/// EGA 10h (640×350×16, monitor 5154): 16 kolorów palety adaptacyjnej (median cut) przyciągniętych do najbliższych z 64 kolorów EGA,
/// zapisanych do rejestrów palety atrybutów 0–15 jako kody rgbRGB.
/// </summary>
public sealed class Ega350PictureMode : EgaPictureMode
{
    public override string Id => "10";
    public override string Title => "EGA 640×350×16 (10h), paleta z 64 kolorów";
    public override int Width => 640;
    public override int Height => 350;
    public override double PixelAspect => (4.0 / 3.0) / (640.0 / 350.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var median = Quantizer.MedianCut(fitted, 16);
        var codes = new int[16];
        for (var i = 0; i < 16; i++) codes[i] = i < median.Length ? Quantizer.Nearest(median[i], Ega64) : 0;
        var palette = codes.Select(static code => Ega64[code]).ToArray();
        var indices = Quantizer.Map(fitted, palette, dither);

        var ega = Setup(80, 350, 0x28);
        for (var color = 0; color < 16; color++) SetPaletteRegister(ega, color, (byte)codes[color]);
        WritePlanes(ega, indices, Width, Height, 80);

        var pixels = ReadFrame(ega);
        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(ega.GraphicsWidth, ega.GraphicsHeight, pixels, 0), 0, 0, 1, 1, Width, Height, expected);
    }
}
