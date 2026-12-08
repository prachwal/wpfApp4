using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Chips.C64.VicII;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Wspólne programowanie VIC-II (PAL): 16 KB pamięci wideo, 1 KB RAM kolorów, ramka 384×272 z oknem 320×200 w (<see cref="CycleVicIIHost.BorderLeft"/>, <see cref="CycleVicIIHost.BorderTop"/>).
/// Paleta jest odczytana z samego układu: kolor ramki ($D020) trafia do piksela (0,0) ramki, więc każdy z 16 kolorów da się zmierzyć.
/// </summary>
public abstract class VicIIPictureMode : PictureMode
{
    protected const int ScreenBase = 0x0400, BitmapBase = 0x2000;

    /// <summary>16 kolorów VIC-II jako ARGB, tak jak je pokazuje ramka układu.</summary>
    protected static readonly uint[] Palette = BuildPalette();

    private static uint[] BuildPalette()
    {
        var palette = new uint[16];
        for (var index = 0; index < 16; index++)
        {
            var vic = new CycleVicIIHost(static _ => 0, static _ => 0);
            vic.Write(0x20, (byte)index);
            vic.Advance(2L * C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame);
            palette[index] = vic.FrameBuffer[0];
        }
        return palette;
    }

    /// <summary>Ramka: wszystkie linie rastra jednej ustabilizowanej klatki PAL; okno 320×200 zaczyna się w (BorderLeft, BorderTop).</summary>
    protected static PictureRender Capture(CycleVicIIHost vic, int width, int height, int scaleX, uint[] expected)
    {
        vic.Advance(2L * C64VicIITimingProfile.Pal6569.TotalCyclesPerFrame);
        var pixels = vic.FrameBuffer.ToArray();
        return new PictureRender(new DemoFrame(vic.FrameWidth, vic.FrameHeight, pixels, 0), vic.BorderLeft, vic.BorderTop, scaleX, 1, width, height, expected);
    }

    /// <summary>Nowy układ z pustą pamięcią: obraz i kolory zapisuje tryb.</summary>
    protected static (CycleVicIIHost Vic, byte[] Memory, byte[] Color) NewChip()
    {
        var memory = new byte[0x4000];
        var color = new byte[0x400];
        var vic = new CycleVicIIHost(address => memory[address & 0x3FFF], address => color[address & 0x3FF]);
        return (vic, memory, color);
    }
}

/// <summary>
/// Hires: 320×200, na każdą komórkę 8×8 dwa kolory z 16. Bajt RAM ekranu: górny nibble = tusz (bit 1), dolny = tło (bit 0).
/// Bitmapa pod $2000, ekran pod $0400 ($D018 = $18).
/// </summary>
public sealed class VicIIHiresPictureMode : VicIIPictureMode
{
    public override string Id => "hires";
    public override string Title => "VIC-II hires 320×200, 2 kolory na 8×8";
    public override int Width => 320;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (320.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 8, 8, 2, [.. Enumerable.Range(0, 16)], []);
        var indices = Quantizer.Map(fitted, Palette, dither, 8, 8, cells);

        var (vic, memory, _) = NewChip();
        vic.Write(0x11, 0x3B);   // DEN, tryb bitmapowy (BMM), RSEL, YSCROLL = 3 (domyślny po resecie)
        vic.Write(0x16, 0x08);   // CSEL, MCM wyłączony: hires
        vic.Write(0x18, 0x18);   // ekran $0400, bitmapa $2000

        for (var cellRow = 0; cellRow < 25; cellRow++)
        for (var column = 0; column < 40; column++)
        {
            var cell = cellRow * 40 + column;
            var ink = cells[cell][0];
            var paper = cells[cell][1];
            memory[ScreenBase + cell] = (byte)((ink << 4) | paper);
            for (var line = 0; line < 8; line++)
            {
                byte bits = 0;
                var y = cellRow * 8 + line;
                for (var bit = 0; bit < 8; bit++)
                    if (indices[y * Width + column * 8 + bit] == ink) bits |= (byte)(0x80 >> bit);
                memory[BitmapBase + cell * 8 + line] = bits;
            }
        }

        var expected = indices.Select(static index => Palette[index]).ToArray();
        return Capture(vic, Width, Height, 1, expected);
    }
}

/// <summary>
/// Multicolor: 160×200 (piksel = 2 punkty VIC), komórka 4×8. Pary bitów: 00 = tło wspólne ($D021), 01 = górny nibble bajtu ekranu,
/// 10 = dolny nibble bajtu ekranu, 11 = RAM kolorów (dolny nibble). Tło wybrane raz dla całego obrazu, trzy kolory każdej komórki zachłannie.
/// </summary>
public sealed class VicIIMulticolorPictureMode : VicIIPictureMode
{
    public override string Id => "multicolor";
    public override string Title => "VIC-II multicolor 160×200, 4 kolory na 4×8 (tło wspólne)";
    public override int Width => 160;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (160.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var all = Enumerable.Range(0, 16).ToArray();
        var background = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, all, [])[0][0];
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 4, 8, 3, [.. all.Where(index => index != background)], [background]);
        var indices = Quantizer.Map(fitted, Palette, dither, 4, 8, cells);

        var (vic, memory, color) = NewChip();
        vic.Write(0x11, 0x3B);   // DEN, tryb bitmapowy (BMM), RSEL, YSCROLL = 3
        vic.Write(0x16, 0x18);   // MCM = 1, CSEL
        vic.Write(0x18, 0x18);   // ekran $0400, bitmapa $2000
        vic.Write(0x21, (byte)background);

        for (var cellRow = 0; cellRow < 25; cellRow++)
        for (var column = 0; column < 40; column++)
        {
            var cell = cellRow * 40 + column;
            var palette = cells[cell];   // [tło, para 01, para 10, para 11]
            memory[ScreenBase + cell] = (byte)((palette[1] << 4) | palette[2]);
            color[cell] = (byte)palette[3];
            for (var line = 0; line < 8; line++)
            {
                var y = cellRow * 8 + line;
                byte bits = 0;
                for (var pair = 0; pair < 4; pair++)
                {
                    var index = indices[y * Width + column * 4 + pair];
                    var code = index == palette[0] ? 0 : index == palette[1] ? 1 : index == palette[2] ? 2 : 3;
                    bits |= (byte)(code << (6 - (pair * 2)));
                }
                memory[BitmapBase + cell * 8 + line] = bits;
            }
        }

        var expected = indices.Select(static index => Palette[index]).ToArray();
        return Capture(vic, Width, Height, 2, expected);
    }
}
