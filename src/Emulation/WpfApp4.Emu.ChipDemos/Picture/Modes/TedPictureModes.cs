using WpfApp4.Emu.Machines.Plus4;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Wspólne programowanie TED 7360 (PAL): kolor 7-bitowy (3 bity jasności, 4 bity barwy), ramka 384×264, okno 320×200 w (<see cref="Ted7360.BorderLeft"/>, <see cref="Ted7360.BorderTop"/>)
/// przy YSCROLL = 3 (domyślny). Bitmapa z RAM pod $2000 ($FF12 bity 3–5), ekran (kolory) pod $0800 ($FF14), kod ekranu pod $0C00.
/// Paleta: <see cref="Ted7360.ToArgb"/> dla 128 wartości; kandydaci = pierwsze wystąpienie każdego koloru (czerń powtarza się dla każdej jasności barwy 0).
/// </summary>
public abstract class TedPictureMode : PictureMode
{
    protected const int AttrBase = 0x0800, CodeBase = 0x0C00, BitmapBase = 0x2000;

    /// <summary>128 kolorów TED jako ARGB; indeks = wartość 7-bitowa rejestru koloru.</summary>
    protected static readonly uint[] Palette = Enumerable.Range(0, 128).Select(static index => Ted7360.ToArgb((byte)index)).ToArray();

    /// <summary>Indeksy palety bez powtórzeń barw (kandydaci kwantyzatora).</summary>
    protected static readonly int[] Candidates = Enumerable.Range(0, 128).Where(static index => Array.IndexOf(Palette, Palette[index]) == index).ToArray();

    /// <summary>Nowy układ z pamięcią 64 KB; ROM nie jest używany przez tryby bitmapowe (bit 2 $FF12 = 0 → znaki/bitmapa z RAM).</summary>
    protected static (Ted7360 Ted, byte[] Ram) NewChip()
    {
        var ram = new byte[0x10000];
        return (new Ted7360((address, _) => ram[address & 0xFFFF], pal: true), ram);
    }

    protected static void Program(Ted7360 ted, byte control, byte control2, byte background, byte multicolor2, byte bitmapControl)
    {
        Register(ted, 0x06, control);      // DEN, RSEL = 1, BMM, YSCROLL = 3
        Register(ted, 0x07, control2);     // CSEL = 1, MCM
        Register(ted, 0x12, bitmapControl); // baza bitmapy $2000, RAM
        Register(ted, 0x14, 0x08);         // kolory $0800, kod ekranu $0C00
        Register(ted, 0x15, background);   // tło (MCM: para 00)
        Register(ted, 0x16, multicolor2);  // MCM: para 11
        Register(ted, 0x19, 0x00);         // ramka
    }

    private static void Register(Ted7360 ted, int register, byte value) => ted.Write((ushort)(0xFF00 + register), value);

    /// <summary>Ramka: jedna pełna klatka PAL; okno 320×200 zaczyna się w (BorderLeft, BorderTop).</summary>
    protected static PictureRender Capture(Ted7360 ted, int width, int height, int scaleX, uint[] expected)
    {
        ted.Advance((long)ted.TotalLines * Ted7360.CyclesPerLine);
        return new PictureRender(new DemoFrame(Ted7360.CanvasWidth, Ted7360.CanvasHeight, ted.Canvas.ToArray(), 0),
            Ted7360.BorderLeft, Ted7360.BorderTop, scaleX, 1, width, height, expected);
    }
}

/// <summary>
/// Hires: 320×200, na komórkę 8×8 dwa kolory. Bit 1 = kolor z bajtu koloru ($0800 + komórka), bit 0 = kolor z bajtu kodu ($0C00 + komórka) — zgodnie z Ted7360.RenderLine.
/// </summary>
public sealed class TedHiresPictureMode : TedPictureMode
{
    public override string Id => "hires";
    public override string Title => "TED hires 320×200, 2 kolory na 8×8";
    public override int Width => 320;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (320.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 8, 8, 2, Candidates, []);
        var indices = Quantizer.Map(fitted, Palette, dither, 8, 8, cells);

        var (ted, ram) = NewChip();
        Program(ted, control: 0x3B, control2: 0x08, background: 0, multicolor2: 0, bitmapControl: 0x08);

        for (var cellRow = 0; cellRow < 25; cellRow++)
        for (var column = 0; column < 40; column++)
        {
            var offset = cellRow * 40 + column;
            var ink = cells[offset][0];
            var paper = cells[offset][1];
            ram[AttrBase + offset] = (byte)ink;
            ram[CodeBase + offset] = (byte)paper;
            for (var line = 0; line < 8; line++)
            {
                byte bits = 0;
                var y = cellRow * 8 + line;
                for (var bit = 0; bit < 8; bit++)
                    if (indices[y * Width + column * 8 + bit] == ink) bits |= (byte)(0x80 >> bit);
                ram[BitmapBase + offset * 8 + line] = bits;
            }
        }

        var expected = indices.Select(static index => Palette[index]).ToArray();
        return Capture(ted, Width, Height, 1, expected);
    }
}

/// <summary>
/// Multicolor: 160×200 (piksel = 2 punkty), komórka 4×8. Pary: 00 = tło ($FF15), 11 = $FF16 (oba wspólne dla całego obrazu),
/// 01 = bajt kodu ($0C00 + komórka), 10 = bajt koloru ($0800 + komórka) — dwa kolory na komórkę. Zgodnie z gałęzią bitmapy w Ted7360.RenderLine.
/// </summary>
public sealed class TedMulticolorPictureMode : TedPictureMode
{
    public override string Id => "multicolor";
    public override string Title => "TED multicolor 160×200, 4 kolory na 4×8 (2 wspólne, 2 z komórki)";
    public override int Width => 160;
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (160.0 / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var background = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, Candidates, [])[0][0];
        var second = Quantizer.ChooseCellColors(fitted, Palette, Width, Height, 1, [.. Candidates.Where(index => index != background)], [background])[0][1];
        var cells = Quantizer.ChooseCellColors(fitted, Palette, 4, 8, 2, Candidates, [background, second]);   // [tło, wspólny 2, komórki a, b]
        var indices = Quantizer.Map(fitted, Palette, dither, 4, 8, cells);

        var (ted, ram) = NewChip();
        Program(ted, control: 0x3B, control2: 0x18, background: (byte)background, multicolor2: (byte)second, bitmapControl: 0x08);

        for (var cellRow = 0; cellRow < 25; cellRow++)
        for (var column = 0; column < 40; column++)
        {
            var offset = cellRow * 40 + column;
            var palette = cells[offset];   // [tło, wspólny 2, a, b]
            var a = palette[2];
            var b = palette[3];
            ram[CodeBase + offset] = (byte)a;   // para 01
            ram[AttrBase + offset] = (byte)b;   // para 10
            for (var line = 0; line < 8; line++)
            {
                var y = cellRow * 8 + line;
                byte bits = 0;
                for (var pair = 0; pair < 4; pair++)
                {
                    var index = indices[y * Width + column * 4 + pair];
                    var code = index == palette[0] ? 0 : index == a ? 1 : index == b ? 2 : 3;
                    bits |= (byte)(code << (6 - (pair * 2)));
                }
                ram[BitmapBase + offset * 8 + line] = bits;
            }
        }

        var expected = indices.Select(static index => Palette[index]).ToArray();
        return Capture(ted, Width, Height, 2, expected);
    }
}
