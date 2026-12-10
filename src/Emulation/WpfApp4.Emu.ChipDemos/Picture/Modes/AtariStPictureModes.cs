using WpfApp4.Emu.Machines.AtariSt;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>Zapis pikseli w układzie planarnym Shiftera Atari ST: słowo 16 pikseli to <c>planes</c> kolejnych słów 16-bitowych, każde z jedną płaszczyzną bitów.</summary>
internal static class AtariStPlanar
{
    public static void PutPixel(byte[] ram, int baseAddress, int planes, int width, int x, int y, int color)
    {
        var rowBytes = width / 16 * planes * 2;
        var wordAddress = baseAddress + y * rowBytes + (x >> 4) * planes * 2;
        var bit = (byte)(0x80 >> (x & 7));
        var byteInWord = (x & 15) >> 3;
        for (var plane = 0; plane < planes; plane++)
            if (((color >> plane) & 1) != 0) ram[wordAddress + plane * 2 + byteInWord] |= bit;
    }

    /// <summary>Zapisuje wpis palety ST: 3 bity na składową (bity 10–8 czerwony, 6–4 zielony, 2–0 niebieski), starszy bajt pod adresem parzystym.</summary>
    public static void WritePalette(AtariStShifter shifter, int index, int red, int green, int blue)
    {
        shifter.Write((uint)(0x40 + index * 2), (byte)(red & 7));
        shifter.Write((uint)(0x41 + index * 2), (byte)(((green & 7) << 4) | (blue & 7)));
    }
}

/// <summary>
/// Wspólne kodowanie obrazu dla Shiftera Atari ST: paleta adaptacyjna (median cut) kwantyzowana do 9-bitowego RGB ST (3 bity na składową, 512 kolorów),
/// zapis planarny do pamięci i renderowanie przez <see cref="AtariStShifter"/> do ramki 640×400.
/// </summary>
public abstract class AtariStPictureMode : PictureMode
{
    protected abstract int Planes { get; }
    protected abstract byte Resolution { get; }

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var colors = 1 << Planes;
        uint[] palette;
        var shifter = new AtariStShifter();
        shifter.Write(0x60, Resolution);
        if (Resolution == 2)
        {
            palette = [0xFF000000u, 0xFFFFFFFFu];
        }
        else
        {
            var raw = Quantizer.MedianCut(fitted, colors);
            palette = new uint[raw.Length];
            for (var i = 0; i < raw.Length; i++)
            {
                var r = To3Bits(raw[i] >> 16);
                var g = To3Bits(raw[i] >> 8);
                var b = To3Bits(raw[i]);
                AtariStPlanar.WritePalette(shifter, i, r, g, b);
                palette[i] = 0xFF000000u | (uint)((r * 255 / 7) << 16 | (g * 255 / 7) << 8 | (b * 255 / 7));
            }
        }

        var indices = Quantizer.Map(fitted, palette, dither);
        var ram = new byte[AtariStProfile.All[0].RamBytes];
        shifter.Write(0x01, 0x01); // baza ekranu 0x010000
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                AtariStPlanar.PutPixel(ram, 0x10000, Planes, Width, x, y, indices[y * Width + x]);

        var pixels = new uint[AtariStShifter.Width * AtariStShifter.Height];
        shifter.Render(ram, pixels);
        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(AtariStShifter.Width, AtariStShifter.Height, pixels, 0), 0, 0,
            AtariStShifter.Width / Width, AtariStShifter.Height / Height, Width, Height, expected);
    }

    private static int To3Bits(uint channel) => (int)(((channel & 0xFF) * 7 + 127) / 255);
}

/// <summary>Atari ST Low: 320×200, 4 płaszczyzny, 16 kolorów z 512.</summary>
public sealed class AtariStLowPictureMode : AtariStPictureMode
{
    public override string Id => "low";
    public override string Title => "Shifter Low 320×200, 16 kolorów z 512";
    public override int Width => 320;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (320.0 / 200.0);
    protected override int Planes => 4;
    protected override byte Resolution => 0;
}

/// <summary>Atari ST Medium: 640×200, 2 płaszczyzny, 4 kolory z 512.</summary>
public sealed class AtariStMediumPictureMode : AtariStPictureMode
{
    public override string Id => "medium";
    public override string Title => "Shifter Medium 640×200, 4 kolory z 512";
    public override int Width => 640;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (640.0 / 200.0);
    protected override int Planes => 2;
    protected override byte Resolution => 1;
}

/// <summary>Atari ST High: 640×400, jedna płaszczyzna, monochromatyczny (monitor SM124).</summary>
public sealed class AtariStHighPictureMode : AtariStPictureMode
{
    public override string Id => "high";
    public override string Title => "Shifter High 640×400, monochromatyczny";
    public override int Width => 640;
    public override int Height => 400;
    public override double PixelAspect => (4.0 / 3.0) / (640.0 / 400.0);
    protected override int Planes => 1;
    protected override byte Resolution => 2;
}
