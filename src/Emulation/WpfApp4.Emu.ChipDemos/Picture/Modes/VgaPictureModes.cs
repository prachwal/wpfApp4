using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Wspólne programowanie VGA przez porty (sekwenser, CRTC, grafika, atrybuty, DAC 3C8h/3C9h) i zapis przez <see cref="VgaAdapter.WriteMemory"/>.
/// Paleta: wartości 8-bitowe obrazu zapisywane do DAC jako 6-bitowe (składowa &gt;&gt; 2), a kolory w ramce to wartości z
/// <see cref="VgaAdapter.CopyDacPaletteTo"/> (6 → 8 bitów: v·4 + v/16), tak jak robi to sam układ.
/// </summary>
public abstract class VgaPictureMode : PictureMode
{
    protected const uint ApertureA000 = 0xA0000;

    /// <summary>Zapisuje paletę do DAC (od indeksu 0, reszta czarna) i zwraca 256 kolorów ARGB odczytanych z DAC przez układ.</summary>
    protected static uint[] ProgramDac(VgaAdapter vga, IReadOnlyList<uint> palette)
    {
        vga.Out(0x3C8, 0);
        for (var index = 0; index < 256; index++)
        {
            var colour = index < palette.Count ? palette[index] : 0xFF000000u;
            vga.Out(0x3C9, (byte)(((colour >> 16) & 0xFF) >> 2));
            vga.Out(0x3C9, (byte)(((colour >> 8) & 0xFF) >> 2));
            vga.Out(0x3C9, (byte)((colour & 0xFF) >> 2));
        }
        var argb = new uint[256];
        vga.CopyDacPaletteTo(argb);
        return argb;
    }

    /// <summary>Tryb 13h: 320×200 chain-4 (bajt h trafia do płaszczyzny h &amp; 3 pod adresem h ÷ 4), 256 kolorów przez DAC (AC 10h bit 6).</summary>
    protected static VgaAdapter Chain4Setup()
    {
        var vga = new VgaAdapter();
        Crtc(vga, 1, 0x4F);
        Crtc(vga, 0x12, 0x8F);                                  // 400 linii
        Crtc(vga, 7, 0x12);                                     // bit 1: bit 8 wysokości; bit 4: linia porównania 511 (bez split screen)
        Crtc(vga, 9, 0x41);                                     // dwie linie skanowania na wiersz: 200 wierszy obrazu
        Crtc(vga, 0x13, 0x28);
        Crtc(vga, 0x17, 0xE3);
        Crtc(vga, 0x18, 0xFF);
        Seq(vga, 2, 0x0F);
        Seq(vga, 4, 0x0E);                                      // chain-4
        Gc(vga, 5, 0x40);                                       // 256 kolorów (shift 256)
        Gc(vga, 6, 0x05);                                       // grafika, okno A0000h 64 KiB
        Gc(vga, 7, 0x0F);
        Gc(vga, 8, 0xFF);
        Ac(vga, 0x10, 0x41);                                    // grafika, kolor bezpośredni (indeks DAC = bajt)
        return vga;
    }

    /// <summary>Tryb 12h: 640×480×16 planarnie, paleta atrybutów 0–15 → DAC 0–15 (jak po resecie).</summary>
    protected static VgaAdapter PlanarSetup()
    {
        var vga = new VgaAdapter();
        Crtc(vga, 1, 0x4F);
        Crtc(vga, 0x12, 0xDF);                                  // 480 linii
        Crtc(vga, 7, 0x12);                                     // bit 1: bit 8 wysokości; bit 4: bit 8 linii porównania (0x1FF, bez split screen)
        Crtc(vga, 9, 0x00);
        Crtc(vga, 0x13, 0x28);                                  // 80 bajtów na wiersz
        Crtc(vga, 0x17, 0xE3);
        Crtc(vga, 0x18, 0xFF);
        Seq(vga, 2, 0x0F);
        Seq(vga, 4, 0x06);                                      // bez chain-4, bez odd/even
        Gc(vga, 5, 0x00);
        Gc(vga, 6, 0x05);
        Gc(vga, 7, 0x0F);
        Gc(vga, 8, 0xFF);
        for (var color = 0; color < 16; color++) Ac(vga, (byte)color, (byte)color);
        Ac(vga, 0x12, 0x0F);
        Ac(vga, 0x10, 0x01);                                    // grafika, paleta
        return vga;
    }

    /// <summary>Zapis planarny: bit x (MSB pierwszy) każdego wiersza, płaszczyzna p = bit p indeksu.</summary>
    protected static void WritePlanes(VgaAdapter vga, byte[] indices, int width, int height, int bytesPerRow)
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
            Seq(vga, 2, (byte)(1 << plane));
            for (var address = 0; address < planes[plane].Length; address++)
                vga.WriteMemory(ApertureA000 + (uint)address, planes[plane][address]);
        }
        Seq(vga, 2, 0x0F);
    }

    protected static void Crtc(VgaAdapter vga, byte index, byte value) { vga.Out(0x3D4, index); vga.Out(0x3D5, value); }
    protected static void Seq(VgaAdapter vga, byte index, byte value) { vga.Out(0x3C4, index); vga.Out(0x3C5, value); }
    protected static void Gc(VgaAdapter vga, byte index, byte value) { vga.Out(0x3CE, index); vga.Out(0x3CF, value); }

    /// <summary>Rejestr atrybutów: odczyt statusu zeruje przerzutnik indeks/dane; potem indeks z bitem PAS i dane.</summary>
    protected static void Ac(VgaAdapter vga, byte index, byte value)
    {
        vga.In(0x3DA);
        vga.Out(0x3C0, (byte)(index | 0x20));
        vga.Out(0x3C0, value);
    }
}

/// <summary>VGA 13h: 320×200×256, paleta adaptacyjna (median cut, 256 kolorów) zapisana do DAC.</summary>
public sealed class Vga13PictureMode : VgaPictureMode
{
    public override string Id => "13";
    public override string Title => "VGA 320×200×256 (13h), paleta DAC";
    public override int Width => 320;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (320.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var vga = Chain4Setup();
        var dac = ProgramDac(vga, Quantizer.MedianCut(fitted, 256));
        var indices = Quantizer.Map(fitted, dac, dither);
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
            vga.WriteMemory(ApertureA000 + (uint)((y * Width) + x), indices[(y * Width) + x]);

        var raw = new byte[vga.GraphicsWidth * vga.GraphicsHeight];
        vga.CopyGraphicsFrameTo(raw);
        var pixels = raw.Select(index => dac[index]).ToArray();
        var expected = indices.Select(index => dac[index]).ToArray();
        return new PictureRender(new DemoFrame(vga.GraphicsWidth, vga.GraphicsHeight, pixels, 0), 0, 0, 1, 1, Width, Height, expected);
    }
}

/// <summary>VGA 12h: 640×480×16 planarnie, 16 kolorów palety adaptacyjnej (median cut) zapisanych do DAC 0–15 z 262144 możliwych.</summary>
public sealed class Vga12PictureMode : VgaPictureMode
{
    public override string Id => "12";
    public override string Title => "VGA 640×480×16 (12h), paleta DAC";
    public override int Width => 640;
    public override int Height => 480;
    public override double PixelAspect => (4.0 / 3.0) / (640.0 / 480.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var vga = PlanarSetup();
        var dac = ProgramDac(vga, Quantizer.MedianCut(fitted, 16));
        var palette = dac.Take(16).ToArray();
        var indices = Quantizer.Map(fitted, palette, dither);
        WritePlanes(vga, indices, Width, Height, 80);

        var raw = new byte[vga.GraphicsWidth * vga.GraphicsHeight];
        vga.CopyGraphicsFrameTo(raw);
        var pixels = raw.Select(index => dac[index]).ToArray();
        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(vga.GraphicsWidth, vga.GraphicsHeight, pixels, 0), 0, 0, 1, 1, Width, Height, expected);
    }
}
